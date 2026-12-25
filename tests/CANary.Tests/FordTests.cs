using CANary.Core;
using CANary.Diagnostics;
using CANary.Storage;

namespace CANary.Tests;

public class FordTests
{
    [Fact]
    public void Default_scan_identifies_the_vehicle_without_experimental_transmissions()
    {
        using var ex = new IdentityReplay("33","NO DATA");
        var scan = ex.Scan(default);
        Assert.True(FordVehicle.Identify(scan.Rows)?.ReferenceTruck);
        Assert.DoesNotContain("STPR\r",ex.Writes);
        Assert.DoesNotContain("22F188\r",ex.Writes);
    }

    [Fact]
    public void Late_responder_is_checked_and_addressing_loss_identifies_the_failed_target()
    {
        using var device = new IdentityReplay("33","NO DATA",true);
        var scan=device.Scan(default,discoverFord:true);
        Assert.Contains("ATSH7E1\r",device.Writes);
        Assert.Equal("ATCRA72E\r",device.Writes.Last());
        var body = ModuleExplorer.Build(scan,[]).Single(m=>m.Address=="72E");
        Assert.Equal("Read failed",body.State);
        Assert.Null(body.FaultCount);
    }

    [Theory]
    [InlineData("A6 [AT]", true)]
    [InlineData("A7 [AT]", false)]
    [InlineData("A8 [AT]", false)]
    [InlineData("A6", false)]
    [InlineData("A6 [ST]", false)]
    [InlineData("A6 [AT] extra", false)]
    [InlineData("33\rA6 [AT]", false)]
    public void Protocol_gate_requires_one_verified_form(string protocol, bool eligible)
    {
        using var device = new IdentityReplay(protocol, "NO DATA");
        device.Scan(default, discoverFord:true);
        Assert.Equal(eligible, device.Writes.Contains("22F188\r"));
    }

    [Fact]
    public void Contradictory_protocol_evidence_blocks_entry_and_stops_at_failed_restore()
    {
        using var mismatch=new IdentityReplay("A6 [AT]","NO DATA",atProtocol:"A7");
        mismatch.Scan(default,true);
        Assert.DoesNotContain("22F188\r",mismatch.Writes);
        using var changed=new IdentityReplay("A6 [AT]","NO DATA",failRestore:true);
        var partial=changed.Scan(default,true);
        Assert.Contains("restored",partial.Interruption);
        Assert.Equal("ATDPN\r",changed.Writes.Last());
    }

    private sealed class IdentityReplay(string protocol, string reply, bool late=false, string atProtocol="A6", bool failRestore=false) : Adapter
    {
        public readonly List<string> Writes = [];
        protected override string Transfer(string frame,int timeoutMs,CancellationToken token)
        {
            Writes.Add(frame);
            return frame switch
            {
                "STDI\r" => "OBDLink EX r2.7.1",
                "STI\r" => "STN2232 v5.10.3",
                "ATWS\r" => "ELM327 v1.4b",
                "0100\r" => "7E8 06 41 00 00 00 00 00",
                "03\r" when late => "7E8 04 43 01 04 57\r7E9 02 43 00",
                "03\r" => "7E8 04 43 01 04 57",
                "ATCRA72E\r" when late => throw new TimeoutException(),
                "07\r" => "7E8 02 47 00",
                "0A\r" => "7E8 02 4A 00",
                "020200\r" => "7E8 05 42 02 00 00 00",
                "0900\r" => "7E8 06 49 00 40 00 00 00",
                "0902\r" => "7E8 10 14 49 02 01 31 46 54\r7E8 21 45 57 31 45 50 31 46\r7E8 22 46 41 30 30 30 30 30",
                "0600\r" => "7E8 06 46 00 00 00 00 00",
                "STPR\r" => protocol,
                "ATDPN\r" when failRestore && Writes.Count(w=>w=="ATDPN\r")>1 => "A7",
                "ATDPN\r" => atProtocol,
                "22F188\r" when reply=="timeout" => throw new TimeoutException(),
                "22F188\r" => reply,
                _ => "OK"
            };
        }
        public override void Dispose() { }
    }

    [Theory]
    [InlineData("53","NO DATA")]
    [InlineData("33","7EA 06 62 F1 88 41 42 43")]
    [InlineData("33","7E8 06 62 F1 89 41 42 43")]
    [InlineData("33","timeout")]
    public void Missing_or_wrong_identity_does_not_erase_standard_codes(string protocol,string reply)
    {
        using var device = new IdentityReplay(protocol,reply);
        var scan=device.Scan(default,discoverFord:true);
        Assert.True(scan.Partial);
        Assert.False(scan.StandardPartial);
        Assert.Contains(scan.Rows,r=>r.FaultCode=="P0457");
        Assert.DoesNotContain(scan.Rows,r=>r.Section=="Ford enhanced" && r.HasSample);
        if (protocol!="33") Assert.DoesNotContain("22F188\r",device.Writes);
        if (reply=="timeout")
        {
            Assert.Equal("22F188\r",device.Writes.Last());
            Assert.Contains(scan.Rows,r=>r.Section=="Ford enhanced" && r.Module=="7E8" && r.State==ReadingState.NoData);
        }
    }

    [Theory]
    [InlineData("22F190")]
    [InlineData("22F188\r04")]
    [InlineData("ATSH123")]
    [InlineData("ATFCSH123")]
    [InlineData("ATFCSD040000")]
    [InlineData("1902FF")]
    [InlineData("2EF188")]
    public void Discovery_cannot_expand_the_allowlist(string command) =>
        Assert.Throws<ArgumentException>(()=>Adapter.Frame(command));

    [Fact]
    public void Offline_scan_retains_identity_while_shared_coverage_omits_software_ids()
    {
        using var sim = new SimulatedAdapter(Scenario.Ford);
        List<Entry> items = [];
        sim.Traffic += raw=>items.Add(new(items.Count,Raw:raw));
        var scan = sim.Scan(default,discoverFord:true);
        var session = new Session(new(new("simulator","Simulation"),"Scan",DateTimeOffset.Now,items.Count),items,scan);
        var path = Path.GetTempFileName();
        try
        {
            SessionFile.Write(path,session);
            var copy = SessionFile.Open(path);
            var modules = ModuleExplorer.Build(copy.Scan!,copy.Items.Select(i=>i.Raw!));
            Assert.Contains(modules,m=>m.Identity.Contains("SIM-BCM-01") && m.Raw.Contains("72E 21"));
            var json = Share.Json(copy);
            Assert.DoesNotContain("SIM-BCM-01",json);
            Assert.DoesNotContain(scan.Vins.Single().Value,json);
            Assert.Contains("72E",json);
            Assert.Contains("Ford enhanced",json);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Explorer_keeps_sources_separate_and_only_trusts_complete_status_checks()
    {
        using var sim = new SimulatedAdapter(Scenario.Ford);
        var raw = new List<Exchange>();
        sim.Traffic += raw.Add;
        var scan = sim.Scan(default,discoverFord:true);
        var modules = ModuleExplorer.Build(scan,raw);
        var body = Assert.Single(modules,m=>m.Address=="72E");
        Assert.Null(body.FaultCount);
        Assert.Contains("SIM-BCM-01",body.Identity);
        Assert.Contains("72E 21",body.Raw);
        Assert.DoesNotContain("7E8",body.Raw);
        Assert.Equal("Not detected",modules.Single(m=>m.Address=="73E").State);
        Assert.Equal(0, modules.Single(m=>m.Address=="7E8").FaultCount);
        Assert.Equal(5,modules.Count);
        using var other = new SimulatedAdapter(Scenario.Misfire);
        var standard = other.Scan(default);
        Assert.DoesNotContain("STPR",other.Commands);
        var pcm = ModuleExplorer.Build(standard,[]).Single(m=>m.Address=="7E8");
        Assert.Equal(2,pcm.FaultCount);
        Assert.Contains(pcm.Rows,r=>r.Name=="Pending" && r.FaultCode=="P0302");
        var partial = standard with {Rows=standard.Rows.Where(r=>r.Name!="Permanent").ToArray()};
        Assert.Null(ModuleExplorer.Build(partial,[]).Single(m=>m.Address=="7E8").FaultCount);
    }

    [Fact]
    public void Ford_discovery_reads_only_software_identity_and_restores_standard_addressing()
    {
        using var ex = new SimulatedAdapter(Scenario.Ford);
        var scan = ex.Scan(default,discoverFord:true);
        Assert.True(FordVehicle.Identify(scan.Rows)?.ReferenceTruck);
        var rows = scan.Rows.Where(r=>r.Section=="Ford enhanced").ToArray();
        Assert.Contains(rows,r=>r.Module=="72E" && r.Value=="SIM-BCM-01" && r.State==ReadingState.Valid);
        Assert.Contains(rows,r=>r.Module=="7D8" && r.State==ReadingState.Unsupported);
        Assert.Contains(rows,r=>r.Module=="73E" && r.State==ReadingState.NotDetected);
        Assert.Contains(rows,r=>r.Module=="7E8" && r.State==ReadingState.Undecoded);
        Assert.False(scan.Partial);
        Assert.Equal(["ATFCSM0","ATCRA","ATSH7DF","STPR"],ex.Commands.TakeLast(4));
        Assert.All(ex.Commands.Where(c=>c.StartsWith("22")),c=>Assert.Equal("22F188",c));
        Assert.Equal(rows.Length,ex.Commands.Count(c=>c=="22F188"));
        Assert.DoesNotContain(rows,r=>r.FaultCode!=null || r.Sensor!=null);
    }

    [Theory]
    [InlineData("1FTEW1EP1FFA00000", true)]
    [InlineData("1FTEX1EP3FFB00001", true)]
    [InlineData("1FTEW1EP0FFA00000", false)]
    [InlineData("1FTEW1EF2FFA00000", false)]
    [InlineData("1FTEW1CP8FFA00000", false)]
    [InlineData("1TEST123456789012", false)]
    public void Only_an_unambiguous_checked_reference_VIN_enables_the_Ford_plan(string vin, bool eligible)
    {
        ScanRow Id(string value) => new("7E8","Vehicle","VIN",value);
        Assert.Equal(eligible, FordVehicle.Identify([Id(vin)])?.ReferenceTruck == true);
        Assert.Null(FordVehicle.Identify([Id(vin),Id("3C6NOTAVALIDVIN00")]));
        Assert.Null(FordVehicle.Identify([]));
    }
}
