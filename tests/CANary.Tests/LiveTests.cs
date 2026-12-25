using CANary.Core;
using CANary.Diagnostics;

namespace CANary.Tests;

public class LiveTests
{
    [Fact]
    public void Evap_uses_only_available_sources_and_prioritizes_the_primary_pair()
    {
        var all=SensorSetting.EvapPids.Select(pid=>new SensorId("7E8",pid)).Append(new("7E9",0x2E)).Append(new("7E8",17));
        var plan=SensorSetting.Evap(all).ToList();
        Assert.Equal(14,plan.Count);
        Assert.All(plan.Where(s=>s.Sensor.Pid is 0x2E or 0x54),s=>Assert.Equal(Priority.High,s.Priority));
        Assert.DoesNotContain(plan,s=>s.Sensor.Pid==17);
        Assert.Single(SensorSetting.Evap([new("7E9",0x54)]));
        Assert.Empty(SensorSetting.Evap([new("7E8",17)]));
        Assert.Equal(0,MeasurementsForTest(0x2E,"00"));
        Assert.Equal(-2,MeasurementsForTest(0x54,"FFFE"));

        static double? MeasurementsForTest(int pid,string raw) =>
            Adapter.Reinterpret(new("7E8","Snapshot","Raw",raw,ReadingState.Undecoded){Sensor=new("7E8",pid)})?.Number;
    }

    [Fact]
    public void Resume_discards_the_unverified_inflight_exchange()
    {
        using var sim=new SimulatedAdapter(Scenario.Healthy);
        var scan=sim.Scan(default);
        var plan=new Dictionary<SensorId,Priority>{{new("7E8",12),Priority.High}};
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        int resumes=0;
        Adapter Open()
        {
            var adapter=new SimulatedAdapter(Scenario.Healthy);
            adapter.Traffic+=e=>{ if(e.Command=="010C") resumes++; };
            return adapter;
        }
        var captured=new List<Exchange>();
        Assert.Throws<OperationCanceledException>(()=>Adapter.Monitor(Open,scan,plan,_=>{},r=>{if(r)cancel.Cancel();},
            cancel.Token,captured.Add,()=>resumes));
        Assert.DoesNotContain(captured,e=>e.Command=="010C");
    }

    [Fact]
    public void Profile_round_trips_named_priorities_and_rejects_invalid_input()
    {
        string path = Path.GetTempFileName();
        try
        {
            var id = new SensorId("7E8", 12);
            SensorSetting.Save(path, [new(id, Priority.Low)]);
            Assert.Contains("Low", File.ReadAllText(path));
            Assert.Equal(Priority.Low, SensorSetting.Load(path)[id]);
            Assert.Equal(Priority.High, id.DefaultPriority);
            File.WriteAllText(path, "[null]");
            Assert.Throws<System.Text.Json.JsonException>(() => SensorSetting.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Lost_prompt_does_not_starve_healthy_sensors_on_reconnect()
    {
        using var sim = new SimulatedAdapter(Scenario.Healthy);
        var scan = sim.Scan(default);
        var plan = new Dictionary<SensorId, Priority>
        {
            [new("7E8", 12)] = Priority.High,
            [new("7E8", 5)] = Priority.Low
        };
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Adapter Open()
        {
            var adapter = new SimulatedAdapter(Scenario.Healthy);
            adapter.Exchange += (command, _) =>
            {
                if (command == "010C") throw new TimeoutException();
            };
            return adapter;
        }
        ScanRow? healthy = null;
        Assert.Throws<OperationCanceledException>(() => Adapter.Monitor(Open, scan, plan, row =>
        {
            if (row.Number == null) return;
            healthy = row;
            cancel.Cancel();
        }, _ => { }, cancel.Token));
        Assert.Equal(5, healthy?.Sensor?.Pid);
    }

    [Fact]
    public void Saturated_adapter_favors_rpm_without_starving_other_readings()
    {
        using var sim = new SimulatedAdapter(Scenario.Healthy);
        var scan = sim.Scan(default);
        var plan = scan.Sensors.ToDictionary(r => r.Sensor!, r => r.Sensor!.Pid == 12 ? Priority.High : Priority.Low);
        var live = sim.StartMonitoring(scan, plan, default);
        var samples = new List<ScanRow>();
        for (int ms = 0; ms < 20000; ms += 200) live.Poll(ms, samples.Add, default);
        Assert.Equal(plan.Count, samples.Select(r => r.Sensor).Distinct().Count());
        Assert.True(samples.Count(r => r.Sensor!.Pid == 12) > 35);
    }

    [Fact]
    public void Fuel_trims_decode_negative_and_positive_percentages()
    {
        using var ex = new TrimReplay();
        var scan = ex.Scan(default);
        Assert.Equal(new double?[] { -25, 0, 12.5, 25 }, scan.Sensors.Select(r => r.Number));
        Assert.All(scan.Sensors, r => Assert.Equal("%", r.Unit));
    }

    private sealed class TrimReplay : Adapter
    {
        protected override string Transfer(string frame, int timeoutMs, CancellationToken token) => frame switch
        {
            "STDI\r" => "OBDLink EX r1.0.0",
            "STI\r" => "STN2232 v5.10.3",
            "ATWS\r" => "ELM327 v1.4b",
            "0100\r" => "7E8 06 41 00 07 80 00 00",
            "0106\r" => "7E8 03 41 06 60",
            "0107\r" => "7E8 03 41 07 80",
            "0108\r" => "7E8 03 41 08 90",
            "0109\r" => "7E8 03 41 09 A0",
            _ => "OK"
        };
        public override void Dispose() { }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lost_connection_leaves_a_gap_and_only_recovers_if_not_cancelled(bool stop)
    {
        using var sim = new SimulatedAdapter(Scenario.Healthy);
        var scan = sim.Scan(default);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var plan = new Dictionary<SensorId, Priority> { [new("7E8", 12)] = Priority.High };
        int opened = 0;
        Adapter Open()
        {
            var adapter = new SimulatedAdapter(Scenario.Healthy);
            if (++opened == 1) adapter.Exchange += (command, _) =>
            {
                if (command == "010C") throw new IOException("USB disconnected");
            };
            return adapter;
        }
        var states = new List<ReadingState>();
        Assert.Throws<OperationCanceledException>(() => Adapter.Monitor(Open, scan, plan, row =>
        {
            states.Add(row.State);
            if (row.Number != null) cancel.Cancel();
        }, recovering => { if (recovering && stop) cancel.Cancel(); }, cancel.Token));
        Assert.Equal(stop ? 1 : 2, opened);
        Assert.Equal(ReadingState.NoData, states.First());
        if (!stop) Assert.Equal(ReadingState.Valid, states.Last());
    }

    [Fact]
    public void Different_vehicle_cannot_resume_a_live_session()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var scan = ex.Scan(default);
        var other = scan with { Rows = scan.Rows.Select(r => r.Name == "VIN"
            ? r with { Value = "1TEST123456789013" } : r).ToArray() };
        var plan = new Dictionary<SensorId, Priority> { [new("7E8", 12)] = Priority.High };
        Assert.Throws<InvalidOperationException>(() => ex.StartMonitoring(other, plan, default));
        Assert.Equal("0902", ex.Commands.Last());
    }

    [Theory]
    [InlineData("°C", 100, "°F", 212)]
    [InlineData("km/h", 100, "mph", 62.1371)]
    [InlineData("kPa", 100, "psi", 14.5038)]
    [InlineData("g/s", 100, "lb/min", 13.2277)]
    public void Us_display_converts_from_original_units(string original, double n, string unit, double expected)
    {
        var display = DisplayUnit.For(original, true);
        Assert.Equal(unit, display.Label);
        Assert.Equal(expected, display.Convert(n), 4);
        Assert.Equal(n, DisplayUnit.For(original, false).Convert(n));
    }

    [Fact]
    public void Live_simulator_varies_and_backs_off_after_a_missing_read()
    {
        using var ex = new SimulatedAdapter(Scenario.Dropout);
        var scan = ex.Scan(CancellationToken.None);
        var id = new SensorId("7E8", 12);
        var live = ex.StartMonitoring(scan, new Dictionary<SensorId, Priority> { [id] = Priority.High }, default);
        var samples = new List<ScanRow>();
        for (int ms = 0; ms < 6000; ms += 100) live.Poll(ms, samples.Add, default);
        Assert.Contains(samples, s => s.State == ReadingState.NoData);
        Assert.True(samples.Count < 60);
        Assert.True(samples.Select(s => s.Number).Distinct().Count() > 5);
        Assert.All(samples, row => Assert.Equal(id, row.Sensor));
    }

    [Fact]
    public void Reject_unadvertised_parameters_before_sending_any_requests()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var scan = ex.Scan(default);
        int before = ex.Commands.Count;
        var selection = new Dictionary<SensorId, Priority> { [new("7E8", 0x11)] = Priority.High };
        Assert.Throws<ArgumentException>(() => ex.StartMonitoring(scan, selection, default));
        Assert.Equal(before, ex.Commands.Count);
    }

    [Fact]
    public void Missed_reads_break_the_graph_and_do_not_bias_statistics()
    {
        var history = new SensorHistory(Priority.High);
        ScanRow Rpm(double n) => new("7E8", "Snapshot", "Engine speed", $"{n} rpm") { Number = n };
        history.Append(0, Rpm(800));
        history.Append(100, new("7E8", "Coverage", "010C", "No response", ReadingState.NoData));
        Assert.True(history.Stale(100));
        history.Append(200, Rpm(1000));
        Assert.Equal(2, history.Count);
        Assert.Equal(800, history.Minimum);
        Assert.Equal(1000, history.Maximum);
        Assert.Equal(900, history.Mean);
        Assert.True(double.IsNaN(history.Points.ElementAt(1).Value));
        Assert.False(history.Stale(200));
        Assert.True(history.Stale(500));
        history.Append(600, Rpm(0));
        Assert.True(double.IsNaN(history.Points.ElementAt(3).Value));
        Assert.Equal(0, history.Minimum);
        history.ResetStatistics();
        Assert.Equal(0, history.Count);
        Assert.Equal(5, history.Points.Count);
        history.Append(61000, Rpm(1200));
        Assert.Equal(1200, history.Mean);
        Assert.Single(history.Points);
    }

    [Fact]
    public void Clock_driven_polling_obeys_priorities_and_never_repeats_static_queries()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var scan = ex.Scan(CancellationToken.None);
        var plan = new Dictionary<SensorId, Priority>
        {
            [new("7E8", 12)] = Priority.High,
            [new("7E8", 4)] = Priority.Medium,
            [new("7E8", 5)] = Priority.Low
        };
        var live = ex.StartMonitoring(scan, plan, CancellationToken.None);
        int initial = ex.Commands.Count;
        var readings = new List<ScanRow>();
        for (long ms = 0; ms < 1000; ms += 10)
            live.Poll(ms, readings.Add, CancellationToken.None);
        var writes = ex.Commands.Skip(initial).ToArray();
        Assert.Equal(10, writes.Count(f => f == "010C"));
        Assert.Equal(5, writes.Count(f => f == "0104"));
        Assert.Single(writes, f => f == "0105");
        Assert.Equal(16, writes.Length);
        Assert.Equal(16, readings.Count);
        Assert.All(readings, r => Assert.True(plan.ContainsKey(r.Sensor!)));
    }

    [Fact]
    public void Snapshot_exposes_unrounded_live_values_by_module_and_pid()
    {
        using var ex = new SimulatedAdapter(Scenario.Misfire);
        var scan = ex.Scan(CancellationToken.None);
        var speed = Assert.Single(scan.Sensors, row => row.Sensor == new SensorId("7E8", 0x0C));
        Assert.Equal(750, speed.Number);
        Assert.Equal("rpm", speed.Unit);
        var load = Assert.Single(scan.Sensors, row => row.Sensor!.Pid == 4);
        Assert.Equal(20.7843137, load.Number!.Value, 6);
        Assert.DoesNotContain(scan.Sensors, row => row.Section != "Snapshot");
    }
}
