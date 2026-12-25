using CANary.Core;

namespace CANary.Storage;

public sealed class Recorder(History history, Vehicle vehicle, Func<IDisposable?>? keepAwake = null, string? observedVin=null)
{
    private readonly Queue<Entry> buffer = new();
    private SessionInfo? current;
    private long offset;
    private bool trimmedGap;
    private long lastEvictedSample;
    private IDisposable? power;
    public bool PowerRequestFailed => Active && keepAwake != null && power == null;
    private void Release()
    {
        current = null;
        power?.Dispose();
        power = null;
    }
    public long? SessionId => current?.Id;
    public bool Active => current != null;

    public void Add(Entry item)
    {
        Trim(item.Ms);
        buffer.Enqueue(item);
        if (current == null) return;
        try { history.Append(current.Id, item with { Ms = Math.Max(0, item.Ms - offset) }); }
        catch { Release(); throw; }
    }

    private void Trim(long now)
    {
        while (buffer.TryPeek(out var e) && e.Ms < now - 60000)
        {
            if (e.Event is "gap_start" or "gap_end") trimmedGap = e.Event=="gap_start";
            if (e.Row?.HasSample==true) lastEvictedSample=e.Ms;
            buffer.Dequeue();
        }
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
        offset = trimmedGap ? Math.Max(0,now-60000) : buffer.FirstOrDefault()?.Ms ?? now;
        if (!trimmedGap && buffer.FirstOrDefault(e=>e.Row?.HasSample==true || e.Event=="gap_start")?.Event=="gap_start")
            offset=Math.Min(offset,Math.Max(lastEvictedSample,Math.Max(0,now-60000)));
        var entries = buffer.Select(e => e with { Ms = e.Ms - offset }).ToList();
        if (trimmedGap) entries.Insert(0,new(0,Event:"gap_start"));
        if (clip) entries.Add(new(now-offset, Event: "marker"));
        var info = new SessionInfo(vehicle, clip ? "Event" : "Recording",
            DateTimeOffset.Now.AddMilliseconds(offset-now), now-offset, !clip, Decoder:"0.6",ObservedVin:observedVin);
        long id = history.Save(new(info, entries));
        if (!clip)
        {
            current = info with { Id = id };
            power = keepAwake?.Invoke();
        }
    }

    public void Abandon() => Release();

    public void Stop(long now, bool interrupted = false)
    {
        if (current == null) return;
        var info = current;
        Release();
        history.Finish(info.Id, info with { Duration = now-offset, Incomplete = interrupted });
    }
}
