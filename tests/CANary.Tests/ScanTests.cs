using CANary.Core;
using CANary.Diagnostics;

namespace CANary.Tests;

public class ScanTests
{
    [Fact]
    public void Interrupted_request_remains_in_the_exchange_log()
    {
        using var ex = new SimulatedAdapter(Scenario.Interrupted);
        var writes = new List<string>();
        ex.Exchange += (command, _) => writes.Add(command);
        ex.Scan(CancellationToken.None);
        Assert.Equal("07", writes.Last());
    }

    [Fact]
    public void Codes_from_a_module_missing_in_initial_discovery_are_not_lost()
    {
        using var ex = new Replay("7E8 02 43 00\r7E9 02 43 00\r7EA 04 43 01 03 02");
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Module == "7EA" && r.Name == "Stored" && r.Value.StartsWith("P0302"));
        Assert.True(scan.Partial);
    }

    [Fact]
    public void Pending_negative_response_can_be_followed_by_final_data()
    {
        using var ex = new Replay("7E8 03 7F 03 78\r7E9 02 43 00\r7E8 04 43 01 03 02");
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Module == "7E8" && r.Name == "Stored" && r.Value.StartsWith("P0302"));
    }

    [Fact]
    public void Vehicle_information_and_monitor_results_preserve_source_and_unknown_scaling()
    {
        using var ex = new SimulatedAdapter(Scenario.Healthy);
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Name == "VIN" && r.Value == "1TEST123456789012" && r.Module == "7E8");
        Assert.Contains(scan.Rows, r => r.Name == "Monitor 01 · Test 81" && r.Value.Contains("0020")
            && r.State == ReadingState.Undecoded);
        Assert.DoesNotContain("020000", ex.Commands);
        Assert.False(scan.Partial);
    }

    [Fact]
    public void Lost_adapter_preserves_earlier_results_and_stops_sending()
    {
        using var ex = new SimulatedAdapter(Scenario.Interrupted);
        var scan = ex.Scan(CancellationToken.None);
        Assert.True(scan.Partial);
        Assert.Contains(scan.Rows, r => r.Value.StartsWith("P0302"));
        Assert.Equal("07", ex.Commands.Last());
    }

    [Fact]
    public void Freeze_frame_is_bound_to_triggering_module_and_frame_zero()
    {
        using var ex = new SimulatedAdapter(Scenario.Misfire);
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Module == "7E8" && r.Section == "Freeze frame 0 · P0302"
            && r.Name == "Engine speed" && r.Value == "1842 rpm");
        Assert.DoesNotContain(scan.Rows, r => r.Module == "7E9" && r.Section.Contains("P0302"));
        Assert.Contains(scan.Rows, r => r.Section == "Snapshot" && r.Value == "750 rpm");
        Assert.Contains(scan.Rows, r => r.Name == "Coolant" && r.Value == "90 °C");
        Assert.Contains(scan.Rows, r => r.Name == "Readiness" && r.Value.Contains("MIL on"));
        Assert.Contains("0120", ex.Commands);
        Assert.Contains("012F", ex.Commands);
        Assert.DoesNotContain("012E", ex.Commands);
    }

    [Theory]
    [InlineData("0100\n")]
    [InlineData("0400")]
    [InlineData("020201")]
    [InlineData("01ff")]
    [InlineData("0902\r04")]
    [InlineData("0800")]
    public void Only_exact_read_shapes_are_accepted(string command)
        => Assert.Throws<ArgumentException>(() => Adapter.Frame(command));

    [Fact]
    public void Discovery_identifies_the_source_of_malformed_frames_in_coverage()
    {
        using var ex = new SimulatedAdapter(Scenario.Partial);
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Module == "7E9" && r.Name == "0100" && r.State == ReadingState.Invalid);
    }

    [Fact]
    public void Invalid_trigger_length_is_a_failure_even_if_other_services_are_complete()
    {
        using var ex = new Replay("7E8 02 43 00\r7E9 02 43 00", true);
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, row => row.Name == "PID 02" && row.State == ReadingState.Invalid);
        Assert.True(scan.Partial);
    }

    private sealed class Replay(string codes, bool badTrigger = false) : Adapter
    {
        protected override string Transfer(string frame, int timeoutMs, CancellationToken token) => frame switch
        {
            "STDI\r" => "OBDLink EX r1.0.0",
            "STI\r" => "STN2232 v5.10.3",
            "ATWS\r" => "ELM327 v1.4b",
            "0100\r" when badTrigger => "7E8 06 41 00 40 00 00 00\r7E9 06 41 00 00 00 00 00",
            "0102\r" => "7E8 03 41 02 03",
            "0100\r" => "7E8 06 41 00 00 00 00 00\r7E9 06 41 00 00 00 00 00",
            "03\r" => codes,
            "07\r" => "7E8 02 47 00\r7E9 02 47 00",
            "0A\r" => "7E8 02 4A 00\r7E9 02 4A 00",
            "020200\r" => "7E8 05 42 02 00 00 00\r7E9 05 42 02 00 00 00",
            "0900\r" => "7E8 06 49 00 00 00 00 00\r7E9 06 49 00 00 00 00 00",
            "0600\r" => "7E8 06 46 00 00 00 00 00\r7E9 06 46 00 00 00 00 00",
            _ => "OK"
        };
        public override void Dispose() { }
    }

    [Fact]
    public void Interleaved_can_frames_keep_sources_and_discard_padding()
    {
        using var ex = new Replay("7E8 10 08 43 03 03 02 C1 23\r7E9 02 43 00 00 00 00 00 00\r7E8 21 41 23 AA AA AA AA AA");
        var scan = ex.Scan(CancellationToken.None);
        Assert.False(scan.Partial);
        Assert.Equal(["P0302 · Cylinder 2 misfire detected","U0123","C0123"],
            scan.Rows.Where(r => r.Module == "7E8" && r.Name == "Stored").Select(r => r.Value));
    }

    [Theory]
    [InlineData("7E8 10 08 43 03 03 02 C1 23\r7E8 22 41 23")]
    [InlineData("7E8 04 43 01 00 00")]
    [InlineData("7E8 02 43 00\r7E8 02 43 00")]
    [InlineData("7E8 04 43 00 03 02")]
    [InlineData("NO DATA")]
    public void Untrustworthy_response_is_never_a_clean_scan(string reply)
    {
        using var ex = new Replay(reply);
        var scan = ex.Scan(CancellationToken.None);
        Assert.True(scan.Partial);
        Assert.DoesNotContain(scan.Rows, r => r.Name == "Stored" && r.State == ReadingState.Valid);
    }

    [Fact]
    public void Misfire_preserves_each_status_and_module_independently()
    {
        using var ex = new SimulatedAdapter(Scenario.Misfire);
        var scan = ex.Scan(CancellationToken.None);
        Assert.Contains(scan.Rows, r => r.Module == "7E8" && r.Name == "Stored" && r.Value.StartsWith("P0302"));
        Assert.Contains(scan.Rows, r => r.Module == "7E8" && r.Name == "Pending" && r.Value.StartsWith("P0302"));
        Assert.Contains(scan.Rows, r => r.Module == "7E9" && r.Name == "Permanent" && r.Value.StartsWith("P0700"));
        Assert.Contains(scan.Rows, r => r.Module == "7E9" && r.Name == "Stored" && r.Value == "No codes");
        Assert.Equal(["P0302 · 7E8 · Frame 0 available", "P0700 · 7E9 · No matching frame 0"], scan.FaultSummary());
        Assert.False(scan.Partial);
    }
}
