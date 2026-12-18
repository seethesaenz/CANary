namespace CANary.Core;

public enum ReadingState { Valid, NoData, Invalid, Undecoded, Unsupported }

public record ScanRow(string Module, string Section, string Name, string Value,
    ReadingState State = ReadingState.Valid)
{
    public DateTimeOffset Received { get; } = DateTimeOffset.UtcNow;
}

public record ScanResult(Connection Connection, IReadOnlyList<ScanRow> Rows)
{
    public bool Partial => Connection.HasInvalidReplies ||
        Rows.Any(r => r.State is ReadingState.Invalid or ReadingState.NoData);
}
