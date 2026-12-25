using CANary.Diagnostics;

namespace CANary.Tests;

public class ConnectionTests
{
    private sealed class Replay(params string[] replies) : Adapter
    {
        private readonly Queue<string> remaining = new(replies);
        public List<string> Writes { get; } = [];
        protected override string Transfer(string frame, int timeoutMs, CancellationToken token)
        {
            Writes.Add(frame);
            if (remaining.Count == 0) throw new TimeoutException();
            return remaining.Dequeue();
        }
        public override void Dispose() { }
    }

    [Fact]
    public void Missing_prompt_limits_identity_to_three_attempts()
    {
        using var replay = new Replay();
        Assert.Throws<TimeoutException>(() => replay.Connect(CancellationToken.None));
        Assert.Equal(["STDI\r", "STDI\r", "STDI\r"], replay.Writes);
    }

    [Fact]
    public void Cancellation_stops_before_the_vehicle_query()
    {
        using var cancellation = new CancellationTokenSource();
        using var ex = new SimulatedAdapter(Scenario.Slow);
        ex.Progress += stage =>
        {
            if (stage == CANary.Core.Stage.WaitingForVehicle) cancellation.Cancel();
        };
        Assert.Throws<OperationCanceledException>(() => ex.Connect(cancellation.Token));
        Assert.DoesNotContain("0100", ex.Commands);
    }

    [Theory]
    [InlineData("OBDLink EX r.", "STN2230 v5.6.0")]
    [InlineData("OBDLink EX r2.7.1", "STN2230 v.")]
    public void Invalid_versions_block_vehicle_traffic(string device, string chip)
    {
        using var replay = new Replay(device, chip);
        Assert.Throws<IOException>(() => replay.Connect(CancellationToken.None));
        Assert.InRange(replay.Writes.Count, 1, 2);
    }

    private static Replay Vehicle(params string[] lines) => new(
        ["OBDLink EX r1.0.0", "STN2232 v5.10.3", "ELM327 v1.4b", "OK", "OK", "OK", "OK", "OK", "OK", "OK", .. lines]);

    [Fact]
    public void Stopped_discards_even_a_well_formed_response()
    {
        using var replay = Vehicle("7E8 06 41 00 BE 3E B8 13\rSTOPPED");
        Assert.Throws<IOException>(() => replay.Connect(CancellationToken.None));
    }

    [Fact]
    public void Unexpected_physical_address_cannot_establish_standard_connectivity()
    {
        using var replay = Vehicle("726 06 41 00 00 00 00 00");
        Assert.Throws<IOException>(()=>replay.Connect(default));
    }

    [Fact]
    public void Discovery_retries_no_data_once_and_writes_exact_frames()
    {
        using var replay = Vehicle("NO DATA", "18 DA F1 10 06 41 00 BE 3E B8 13");
        Assert.Equal(["18DAF110"], replay.Connect(CancellationToken.None).Responders);
        Assert.Equal(["STDI\r","STI\r","ATWS\r","ATE0\r","ATL0\r","ATS1\r","ATH1\r","ATCAF1\r","ATM0\r","ATSP0\r","0100\r","0100\r"], replay.Writes);
    }

    [Theory]
    [InlineData("04")]
    [InlineData("08")]
    [InlineData("0100\r04")]
    [InlineData("STPX")]
    [InlineData("ATZ")]
    [InlineData("")]
    public void Serial_boundary_rejects_unapproved_commands(string command)
    {
        Assert.Throws<ArgumentException>(() => SerialAdapter.Frame(command));
    }

    [Fact]
    public void Serial_boundary_terminates_the_approved_query_once()
    {
        Assert.Equal("0100\r", SerialAdapter.Frame("0100"));
    }

    [Theory]
    [InlineData(Scenario.WrongAdapter)]
    [InlineData(Scenario.NoResponse)]
    [InlineData(Scenario.BadFrame)]
    [InlineData(Scenario.Unplugged)]
    public void Failed_handshake_never_reports_connected(Scenario scenario)
    {
        using var ex = new SimulatedAdapter(scenario);
        Assert.ThrowsAny<IOException>(() => ex.Connect(CancellationToken.None));
        if (scenario == Scenario.WrongAdapter) Assert.Equal(["STDI"], ex.Commands);
    }

    [Fact]
    public void Mixed_frames_preserve_valid_modules_and_warn_about_incomplete_data()
    {
        using var ex = new SimulatedAdapter(Scenario.Partial);
        var result = ex.Connect(CancellationToken.None);
        Assert.True(result.HasInvalidReplies);
        Assert.Equal(["7E8"], result.Responders);
    }

    [Fact]
    public void Healthy_simulator_requires_a_valid_vehicle_reply()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var result = ex.Connect(CancellationToken.None);
        Assert.Equal("OBDLink EX r2.7.1", result.Adapter);
        Assert.Equal(["7E8", "7E9"], result.Responders);
        Assert.Equal(["STDI", "STI", "ATWS", "ATE0", "ATL0", "ATS1", "ATH1", "ATCAF1", "ATM0", "ATSP0", "0100"], ex.Commands);
    }
}
