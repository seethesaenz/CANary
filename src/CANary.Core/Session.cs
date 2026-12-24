namespace CANary.Core;

public record Vehicle(string Key, string Name)
{
    public override string ToString() => Name;
}
public record Exchange(DateTimeOffset Sent, DateTimeOffset Received, string Command, string Response, bool Failed);
public record Entry(long Ms, ScanRow? Row = null, string? Event = null, string? Note = null, Exchange? Raw = null);
public record SessionInfo(Vehicle Vehicle, string Kind, DateTimeOffset Started, long Duration = 0,
    bool Incomplete = false, long Id = 0, string Decoder = "0.4")
{
    public override string ToString() => $"{Started.LocalDateTime:g}   {Kind}   ·   {Vehicle.Name}" +
        (Incomplete ? "   ·   Incomplete" : "");
}
public record Session(SessionInfo Info, List<Entry> Items, ScanResult? Scan = null, string? Report = null)
{
    public IEnumerable<Entry> Timeline => Scan == null ? Items :
        Scan.Sensors.Select(row=>new Entry(Math.Max(0,(long)(row.Received-Info.Started).TotalMilliseconds),row))
            .Concat(Items.Where(i=>i.Event!=null)).OrderBy(i=>i.Ms);
}
