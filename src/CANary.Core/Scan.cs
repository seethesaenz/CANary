namespace CANary.Core;

public enum ReadingState { Valid, NoData, Invalid, Undecoded, Unsupported }

public record ScanRow(string Module, string Section, string Name, string Value,
    ReadingState State = ReadingState.Valid, string? FaultCode = null, string? FrameTrigger = null)
{
    public DateTimeOffset Received { get; } = DateTimeOffset.UtcNow;
}

public record ScanResult(Connection Connection, IReadOnlyList<ScanRow> Rows, string? Interruption)
{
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
