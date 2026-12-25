using CANary.Core;
using CANary.Storage;

namespace CANary.Tests;

public class HistoryTests : IDisposable
{
    [Fact]
    public void Recovery_uses_valid_sample_boundaries_in_history_backup_and_exports()
    {
        var recorder = new Recorder(new History(dir),Truck);
        recorder.Start(0);
        recorder.Add(new(280827,Rpm(800)));
        recorder.Add(new(408934,Event:"gap_start"));
        recorder.Add(new(413800,Event:"gap_end"));
        recorder.Add(new(413802,Rpm(900)));
        recorder.Stop(414000);
        var session=new History(dir).Open(new History(dir).List().Single().Id);
        var file=Path.Combine(dir,"gap.canary");
        SessionFile.Write(file,session);
        foreach (var saved in new[]{session,SessionFile.Open(file)})
        {
            var review=new Review(saved);
            Assert.Equal((280827L,413802L),Assert.Single(review.Gaps));
            Assert.Equal(281025,review.CoveredMilliseconds);
            Assert.Equal(new[]{800d,double.NaN,900d},review.Range(new("7E8",12),0,review.Duration).Select(p=>p.Value));
            Assert.Contains("280827,,,,,gap_start",Share.Csv(saved));
            Assert.Contains("413802",Share.Json(saved));
        }
    }

    [Fact]
    public void Offline_summary_selects_nearest_matching_scans_and_reports_missing_follow_up()
    {
        var db=new History(dir);
        var vehicle=new Vehicle("vin:1TEST123456789012","Truck");
        var start=DateTimeOffset.UnixEpoch.AddDays(1);
        var review=new Review(new(new(vehicle,"Recording",start,2000),[new(0,Rpm(700)),new(1000,Rpm(900))]));
        using var adapter=new CANary.Diagnostics.SimulatedAdapter(CANary.Diagnostics.Scenario.Misfire);
        var scan=adapter.Scan(default);
        void Save(Vehicle v,int seconds,ScanResult result)=>db.Save(new(new(v,"Scan",start.AddSeconds(seconds)),[],result));
        Save(vehicle,-60,scan);
        Save(vehicle,-20,scan);
        Save(Truck,5,scan);
        var first=RecordingSummary.Build(review,db);
        Assert.True(first.MissingFollowUp);
        Assert.Contains(start.AddSeconds(-20).ToString("O"),first.Text);
        Assert.DoesNotContain(start.AddSeconds(-60).ToString("O"),first.Text);
        Assert.Contains("mean 800 rpm",first.Text);
        Assert.Equal(first,RecordingSummary.Build(review,db));
        Save(vehicle,5,scan);
        var paired=RecordingSummary.Build(review,db);
        Assert.False(paired.MissingFollowUp);
        Assert.Contains("Recurring",paired.Text);
        Assert.Contains("identity uncertain",RecordingSummary.Build(new(new(new(Truck,"Recording",start),[])),db).Text);
    }

    [Fact]
    public void A_fault_tied_with_a_sample_survives_backup_event_ordering()
    {
        var session=new Session(new(Truck,"Recording",DateTimeOffset.Now,20000),
            [new(2000,Rpm(700)),new(10000,Rpm(800)),new(10000,Event:"gap_start"),new(20000,Event:"gap_end"),new(20000,Rpm(900))]);
        var path=Path.Combine(dir,"ties.canary");
        SessionFile.Write(path,session);
        foreach (var saved in new[]{session,SessionFile.Open(path)})
            Assert.Equal((10000L,20000L),Assert.Single(new Review(saved).Gaps));
    }

    [Fact]
    public void Summary_discards_stale_cross_gap_or_other_source_pressure_pairs()
    {
        Entry Pressure(long ms,int pid,double value,string source="7E8") =>
            new(ms,new ScanRow(source,"Live","Pressure",""){Sensor=new(source,pid),Unit="kPa",Number=value});
        var items=new List<Entry>{Pressure(0,11,95),Pressure(1500,51,100),Pressure(1600,11,99,"7E9"),
            new(1650,Event:"gap_start"),new(1700,Event:"gap_end"),Pressure(1700,11,97)};
        string Summary()=>RecordingSummary.Build(new(new(new(Truck,"Recording",DateTimeOffset.Now,3000),items)),new History(dir)).Text;
        Assert.DoesNotContain("MAP minus BARO",Summary());
        items.Add(Pressure(1800,51,100));
        Assert.Contains("-3 kPa",Summary());
        items.Add(new(2000,Event:"gap_start"));
        Assert.Contains("1.8–3 s",Summary());
    }

    [Fact]
    public void A_clip_after_a_long_outage_keeps_its_opening_gap()
    {
        var db=new History(dir);
        var recorder=new Recorder(db,Truck);
        recorder.Add(new(100,Rpm(800)));
        recorder.Add(new(140000,Event:"gap_start"));
        recorder.Mark(141000);
        var session=db.Open(db.List().Single().Id);
        Assert.Equal(60000,session.Info.Duration);
        Assert.Equal((0L,60000L),Assert.Single(new Review(session).Gaps));
    }

    [Fact]
    public void Failed_power_request_keeps_recording_and_failed_start_never_requests_power()
    {
        var db=new History(dir);
        var recorder=new Recorder(db,Truck,()=>null);
        recorder.Start(0);
        Assert.True(recorder.PowerRequestFailed);
        recorder.Add(new(10,Rpm(800)));
        recorder.Stop(20);
        Assert.Single(db.Open(db.List().Single().Id).Items);
        var file=Path.Combine(dir,"occupied");
        File.WriteAllText(file,"occupied");
        int acquired=0;
        var blocked=new Recorder(new History(file),Truck,()=>{ acquired++; return null; });
        Assert.ThrowsAny<IOException>(()=>blocked.Start(0));
        Assert.Equal(0,acquired);
    }

    private sealed class Lease(Action release) : IDisposable { public void Dispose()=>release(); }

    [Fact]
    public void Recording_owns_one_power_request_through_recovery_and_releases_on_stop()
    {
        int acquired=0,released=0;
        var recorder=new Recorder(new History(dir),Truck,()=>{
            acquired++;
            return new Lease(()=>released++);
        });
        recorder.Mark(0);
        Assert.Equal(0,acquired);
        recorder.Start(10);
        recorder.Start(20);
        recorder.Add(new(30,Event:"gap_start"));
        Assert.Equal((1,0),(acquired,released));
        recorder.Stop(40,true);
        recorder.Stop(50);
        Assert.Equal((1,1),(acquired,released));
    }

    [Fact]
    public void Failed_database_append_preserves_committed_data_and_ends_recording()
    {
        var db = new History(dir);
        int released=0;
        var recorder = new Recorder(db,Truck,()=>new Lease(()=>released++));
        recorder.Start(0);
        recorder.Add(new(100,Rpm(800)));
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={Path.Combine(dir,"canary.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail BEFORE INSERT ON entries BEGIN SELECT RAISE(ABORT,'disk full'); END;";
            command.ExecuteNonQuery();
        }
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(()=>recorder.Add(new(200,Rpm(900))));
        Assert.False(recorder.Active);
        Assert.Equal(1,released);
        var reopened = db.Open(db.List().Single().Id);
        Assert.True(reopened.Info.Incomplete);
        Assert.Equal(800, Assert.Single(reopened.Items).Row!.Number);
    }

    [Fact]
    public void Profiles_stay_separate_and_renaming_survives_recording_completion()
    {
        var db = new History(dir);
        int released=0;
        var recorder = new Recorder(db,Truck,()=>new Lease(()=>released++));
        recorder.Start(0);
        db.Rename(Truck with {Name="New name"});
        recorder.Stop(100);
        recorder.Start(200);
        recorder.Stop(300);
        new Recorder(db,new Vehicle("simulator","Sim")).Mark(10);
        Assert.Equal(2,db.List().Count(i=>i.Vehicle.Name=="New name"));
        Assert.Equal("Sim",db.List().First().Vehicle.Name);
    }

    [Fact]
    public void Unverified_vehicle_traffic_never_reaches_a_recording()
    {
        using var sim = new CANary.Diagnostics.SimulatedAdapter(CANary.Diagnostics.Scenario.Healthy);
        var scan=sim.Scan(default);
        var other=scan with { Rows=scan.Rows.Select(r=>r.Name=="VIN"?r with { Value="1TEST123456789013" }:r).ToArray() };
        var traffic=new List<Exchange>();
        var plan=new Dictionary<SensorId,Priority>{{new("7E8",12),Priority.High}};
        using var token = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        Assert.Throws<InvalidOperationException>(()=>CANary.Diagnostics.Adapter.Monitor(
            ()=>new CANary.Diagnostics.SimulatedAdapter(CANary.Diagnostics.Scenario.Healthy),
            other,plan,_=>{},_=>{},token.Token,traffic.Add));
        Assert.Empty(traffic);
    }

    [Fact]
    public void Replay_a_scan_and_share_structured_results_without_the_vin()
    {
        using var adapter = new CANary.Diagnostics.SimulatedAdapter(CANary.Diagnostics.Scenario.Misfire);
        var start = DateTimeOffset.UtcNow;
        var scan = adapter.Scan(default);
        var session = new Session(new(Truck,"Scan",start,1000),[],scan);
        var path = Path.Combine(dir,"scan.canary");
        SessionFile.Write(path,session);
        var reopened = SessionFile.Open(path);
        Assert.Equal(scan.Vins.Single().Value,reopened.Scan!.Vins.Single().Value);
        Assert.Equal(750,Assert.Single(new Review(reopened).Range(new("7E8",12),0,1000)).Value);
        string json = Share.Json(reopened);
        Assert.DoesNotContain(scan.Vins.Single().Value,json);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Contains(doc.RootElement.GetProperty("Coverage").EnumerateArray(),
            item=>item.GetProperty("trigger").GetString()=="P0302");
        Assert.Contains("7E8,010C,750,rpm,valid",Share.Csv(reopened));
    }

    [Fact]
    public void Damaged_private_backup_cannot_silently_drop_all_samples()
    {
        var path = Path.Combine(dir,"backup.canary");
        SessionFile.Write(path,new(new(Truck,"Recording",DateTimeOffset.Now,10),[new(1,Rpm(800))]));
        using(var zip=System.IO.Compression.ZipFile.Open(path,System.IO.Compression.ZipArchiveMode.Update))
        {
            zip.GetEntry("readings.ndjson")!.Delete();
            zip.CreateEntry("readings.ndjson");
        }
        Assert.Throws<InvalidDataException>(()=>SessionFile.Open(path));
    }

    [Fact]
    public void Consistent_half_second_rpm_samples_do_not_create_false_dropouts()
    {
        var history = new SensorHistory(Priority.High);
        for (int i=0; i<10; i++) history.Append(500*i,Rpm(850));
        Assert.False(history.Stale(4900));
        Assert.True(history.Stale(5500));
        Assert.Equal(10,history.Points.Count);
        history.Append(5600,Rpm(900));
        Assert.Contains(history.Points,p=>double.IsNaN(p.Value));
    }

    [Fact]
    public void Later_decoder_keeps_original_hex_and_decodes_signed_pressure()
    {
        var old = new ScanRow("7E8","Idle","PID 54","FDCA",ReadingState.Undecoded){Sensor=new("7E8",0x54)};
        var now = CANary.Diagnostics.Adapter.Reinterpret(old);
        Assert.Equal(-566,now!.Number);
        Assert.Equal("Pa",now.Unit);
        Assert.Equal("FDCA",old.Value);
        Assert.Equal(ReadingState.Undecoded,old.State);
    }

    [Fact]
    public void Failed_recheck_cannot_resolve_a_fault_and_gaps_do_not_bias_ranges()
    {
        ScanResult Scan(params ScanRow[] rows) => new(new("","",new() { ["7E8"]=0 },[]),rows,null);
        var scan = Scan(new ScanRow("7E8","Fault codes","Stored","P0457",FaultCode:"P0457"));
        var missing = Scan(new ScanRow("7E8","Fault codes","Stored","No data",ReadingState.NoData));
        Assert.Contains("Unknown",Review.Compare(scan,missing));
        Assert.Contains("No longer detected",Review.Compare(scan,Scan(new ScanRow("7E8","Fault codes","Stored","No codes"))));
        var session = new Session(new(Truck,"Recording",DateTimeOffset.Now,400),
            [new(50,Rpm(800)),new(100,Event:"gap_start"),new(200,Event:"gap_end"),new(250,Rpm(1000)),new(350,Rpm(0))]);
        var series = new Review(session);
        var range = series.Range(new("7E8",12),0,200);
        Assert.Equal(900,range.Where(p=>double.IsFinite(p.Value)).Average(p=>p.Value));
        Assert.True(double.IsNaN(range[1].Value));
        Assert.Equal(0,range[0].Ms);
    }

    [Fact]
    public void Private_backup_roundtrips_but_shared_exports_remove_private_fields()
    {
        var raw = new Exchange(DateTimeOffset.Now, DateTimeOffset.Now,"010C","secret",false);
        var session = new Session(new(Truck,"Recording",DateTimeOffset.Now,200),
            [new(0,Rpm(800)), new(1,Raw:raw), new(100,Event:"note",Note:"secret"), new(110,Event:"gap_start"),
             new(180,Event:"gap_end"),new(200,Rpm(1000))]);
        var file = Path.Combine(dir,"trip.canary");
        SessionFile.Write(file,session);
        var reopened = SessionFile.Open(file);
        Assert.Equal(session.Items,reopened.Items);
        foreach(var exported in new[]{Share.Csv(reopened),Share.Json(reopened)})
        {
            Assert.DoesNotContain("secret",exported);
            Assert.DoesNotContain("Private truck",exported);
            Assert.Contains("800",exported);
            Assert.Contains("gap_start",exported);
        }
        using(var zip=System.IO.Compression.ZipFile.Open(file,System.IO.Compression.ZipArchiveMode.Update))
            zip.CreateEntry("../unsafe");
        Assert.Throws<InvalidDataException>(()=>SessionFile.Open(file));
    }

    [Fact]
    public void Idle_csv_preserves_original_state_and_pairs_only_the_matching_evaluation()
    {
        var file = Path.Combine(dir, "F150-idle-20261218-124108.csv");
        File.WriteAllText(file, """
            "ms","module","pid","state","Measurement","Value","display"
            "82","7E8","06","Valid","Short trim B1 (%)","-4.6875","-4.69%"
            "385","7E8","54","Undecoded","EVAP pressure (Pa)","51","0033"
            """);
        File.WriteAllText(file.Replace("idle","evaluation").Replace(".csv",".md"), "Saved P144C");
        var session = IdleFile.Open(file);
        Assert.Equal("Saved P144C",session.Report);
        Assert.Equal(-4.6875,session.Items[0].Row!.Number);
        Assert.Equal(385,session.Items[1].Ms);
        Assert.Equal("0033",session.Items[1].Row!.Value);
        Assert.Equal("Pa",session.Items[1].Row!.Unit);
        Assert.Equal(ReadingState.Undecoded,session.Items[1].Row!.State);
    }

    private readonly string dir = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(dir, true);
    private static readonly Vehicle Truck = new("manual:1", "Private truck");
    private static ScanRow Rpm(double n) => new("7E8","Snapshot","Engine speed",$"{n} rpm")
        { Sensor = new("7E8",12), Number = n, Unit = "rpm" };

    [Theory]
    [InlineData(90, 61)]
    [InlineData(20, 21)]
    public void Marker_and_recording_keep_one_copy_of_the_available_minute(int seconds, int count)
    {
        var db = new History(dir);
        var recorder = new Recorder(db, Truck);
        for (int i=0; i<=seconds; i++) recorder.Add(new(i*1000, Rpm(i)));
        long now = seconds * 1000;
        recorder.Mark(now);
        Assert.False(recorder.Active);
        var clip = db.Open(db.List().Single().Id);
        Assert.Equal(count, clip.Items.Count(i => i.Row != null));
        Assert.Equal(0, clip.Items.First().Ms);
        Assert.Equal("marker", clip.Items.Last().Event);
        recorder.Start(now);
        recorder.Mark(now);
        recorder.Add(new(now+100, Rpm(123)));
        var recovered = new History(dir).Open(db.List().First().Id);
        Assert.True(recovered.Info.Incomplete);
        Assert.Equal(count+1, recovered.Items.Count(i => i.Row != null));
        recorder.Stop(now+200);
        Assert.False(db.List().First().Incomplete);
    }
}
