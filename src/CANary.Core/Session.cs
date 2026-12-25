namespace CANary.Core;

public record Vehicle(string Key, string Name)
{
    public override string ToString() => Name;
}
public record Exchange(DateTimeOffset Sent, DateTimeOffset Received, string Command, string Response, bool Failed);
public record Entry(long Ms, ScanRow? Row = null, string? Event = null, string? Note = null, Exchange? Raw = null);
public record SessionInfo(Vehicle Vehicle, string Kind, DateTimeOffset Started, long Duration = 0,
    bool Incomplete = false, long Id = 0, string Decoder = "0.4", string? ObservedVin = null)
{
    public override string ToString() => $"{Started.LocalDateTime:g}   {Kind}   ·   {Vehicle.Name}" +
        (Incomplete ? "   ·   Incomplete" : "");
}
public record Session(SessionInfo Info, List<Entry> Items, ScanResult? Scan = null, string? Report = null)
{
    public IEnumerable<Entry> Timeline => Scan == null ? RecordingTimeline() :
        Scan.Sensors.Select(row=>new Entry(Math.Max(0,(long)(row.Received-Info.Started).TotalMilliseconds),row))
            .Concat(Items.Where(i=>i.Event!=null)).OrderBy(i=>i.Ms);

    private IEnumerable<Entry> RecordingTimeline()
    {
        if (!Items.Any(i=>i.Event=="gap_start")) return Items.OrderBy(i=>i.Ms);
        var ordered = Items.OrderBy(i=>i.Ms).ThenBy(i=>i.Event=="gap_end" ? -1 : i.Event=="gap_start" ? 1 : 0).ToList();
        var events = new List<Entry>();
        long lastValid = 0;
        Entry? start = null, recovery = null;
        foreach (var item in ordered)
        {
            if (item.Event=="gap_start" && start==null)
            {
                var note = Info.Decoder=="0.4" ? "Inferred from saved readings" : "Confirmed interruption";
                start = item with { Ms=lastValid, Note=$"{note} · fault at {item.Ms/1000d:0.###} s" };
                events.Add(start);
            }
            if (item.Event=="gap_end" && start!=null) recovery=item;
            if (item.Row?.HasSample!=true) continue;
            if (recovery!=null)
            {
                events.Add(recovery with {Ms=item.Ms});
                start=recovery=null;
            }
            lastValid=item.Ms;
        }
        return ordered.Where(i=>i.Event is not ("gap_start" or "gap_end")).Concat(events)
            .OrderBy(i=>i.Ms).ThenBy(i=>i.Event=="gap_end" ? -1 : i.Event=="gap_start" ? 1 : 0);
    }
}
