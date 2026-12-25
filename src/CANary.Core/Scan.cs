namespace CANary.Core;

public enum ReadingState { Valid, NoData, Invalid, Undecoded, Unsupported, NotDetected }
public sealed record SensorId(string Module, int Pid)
{
    public bool Essential => Pid is 4 or 5 or 12 or 13 or 17;
    public Priority DefaultPriority => Pid switch
    {
        12 or 13 or 17 => Priority.High,
        4 or >= 6 and <= 11 or 16 or 0x23 or 0x59 => Priority.Medium,
        _ => Priority.Low
    };
}
public enum Priority { High = 100, Medium = 200, Low = 1000 }

public record ScanRow(string Module, string Section, string Name, string Value,
    ReadingState State = ReadingState.Valid, string? FaultCode = null, string? FrameTrigger = null)
{
    public DateTimeOffset Received { get; init; } = DateTimeOffset.UtcNow;
    public int? FramePid { get; init; }
    public SensorId? Sensor { get; init; }
    public bool HasSample => State is ReadingState.Valid or ReadingState.Undecoded;
    public bool IsVin => Section=="Vehicle" && Name=="VIN" && State==ReadingState.Valid;
    public double? Number { get; init; }
    public string Unit { get; init; } = "";
}

public record ScanResult(Connection Connection, IReadOnlyList<ScanRow> Rows, string? Interruption)
{
    public IEnumerable<ScanRow> Vins => Rows.Where(r => r.IsVin);
    public IEnumerable<string> RespondingModules() =>
        Connection.Responders.Union(Rows.Where(ModuleExplorer.Detected).Select(r=>r.Module));
    public bool StandardPartial => Connection.HasInvalidReplies ||
        Rows.Any(r=>r.Section!=FordModule.Section && r.State is ReadingState.Invalid or ReadingState.NoData);
    public IEnumerable<ScanRow> Sensors => Rows.Where(r => r.Sensor != null);
    public bool Partial => Connection.HasInvalidReplies ||
        Rows.Any(r => r.State is ReadingState.Invalid or ReadingState.NoData);

    public IEnumerable<string> FaultSummary()
    {
        foreach (var group in Rows.Where(r => r.FaultCode != null).GroupBy(r => (r.Module, r.FaultCode)))
        {
            var trigger = Rows.FirstOrDefault(r => r.Module == group.Key.Module && r.FrameTrigger != null);
            string frame = trigger == null ? "Frame unknown" :
                trigger.FrameTrigger == group.Key.FaultCode ? "Frame 0 available" : "No matching frame 0";
            yield return $"{group.Key.FaultCode} · {group.Key.Module} · {frame}";
        }
    }
}
