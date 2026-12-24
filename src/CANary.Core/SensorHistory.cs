namespace CANary.Core;

public sealed class SensorHistory(Priority priority)
{
    private readonly Queue<(long Ms, double Value)> points = new();
    private readonly Queue<long> arrivals = new();
    private double interval = (int)priority;
    private bool learning = true;
    public IReadOnlyCollection<(long Ms, double Value)> Points => points;
    public ScanRow? Latest { get; private set; }
    public long? LastValidMs { get; private set; }
    public long Count { get; private set; }
    public double Mean { get; private set; }
    public double Minimum { get; private set; }
    public double Maximum { get; private set; }

    public bool Stale(long now) => LastValidMs is long last &&
        (now - last > interval * 1.5 || Latest?.HasSample != true);

    public double Hertz(long now)
    {
        while (arrivals.TryPeek(out long ms) && now - ms >= 5000) arrivals.Dequeue();
        return arrivals.Count / Math.Clamp(now / 1000.0, 1, 5);
    }

    public void Append(long ms, ScanRow row)
    {
        while (points.TryPeek(out var point) && ms - point.Ms > 60000) points.Dequeue();
        // A shared adapter may deliver a steady cadence well below the selected target.
        if (LastValidMs is long last)
        {
            double elapsed = ms - last;
            if (Latest?.HasSample == true && row.HasSample && (learning || !Stale(ms)))
                interval = Math.Clamp(learning ? elapsed : interval * .8 + elapsed * .2, (int)priority, 5000);
            learning = false;
        }
        if (points.Count > 0 && Latest?.Number != null && Stale(ms))
            points.Enqueue((LastValidMs!.Value + (int)priority, double.NaN));

        Latest = row;
        if (!row.HasSample)
        {
            points.Enqueue((ms, double.NaN));
            return;
        }

        LastValidMs = ms;
        arrivals.Enqueue(ms);
        Hertz(ms);
        if (row.Number is not double n) return;
        points.Enqueue((ms, n));
        Minimum = Count == 0 ? n : Math.Min(Minimum, n);
        Maximum = Count == 0 ? n : Math.Max(Maximum, n);
        Count++;
        Mean += (n - Mean) / Count;
    }

    public void ResetStatistics()
    {
        Count = 0;
        Mean = Minimum = Maximum = 0;
    }
}
