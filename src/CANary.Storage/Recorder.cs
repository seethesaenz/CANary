using CANary.Core;

namespace CANary.Storage;

public sealed class Recorder(History history, Vehicle vehicle)
{
    private readonly Queue<Entry> buffer = new();
    private SessionInfo? current;
    private long offset;
    public bool Active => current != null;

    public void Add(Entry item)
    {
        Trim(item.Ms);
        buffer.Enqueue(item);
        if (current == null) return;
        try { history.Append(current.Id, item with { Ms = Math.Max(0, item.Ms - offset) }); }
        catch { current = null; throw; }
    }

    private void Trim(long now)
    {
        while (buffer.TryPeek(out var e) && e.Ms < now - 60000) buffer.Dequeue();
    }

    public void Mark(long now)
    {
        if (Active) Add(new(now, Event: "marker"));
        else Start(now, true);
    }

    public void Start(long now, bool clip = false)
    {
        if (Active) return;
        Trim(now);
        offset = buffer.FirstOrDefault()?.Ms ?? now;
        var entries = buffer.Select(e => e with { Ms = e.Ms - offset }).ToList();
        if (clip) entries.Add(new(now-offset, Event: "marker"));
        var info = new SessionInfo(vehicle, clip ? "Event" : "Recording",
            DateTimeOffset.Now.AddMilliseconds(offset-now), now-offset, !clip);
        long id = history.Save(new(info, entries));
        if (!clip) current = info with { Id = id };
    }

    public void Stop(long now, bool interrupted = false)
    {
        if (current == null) return;
        var info = current;
        current = null;
        history.Finish(info.Id, info with { Duration = now-offset, Incomplete = interrupted });
    }
}
