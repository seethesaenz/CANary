namespace CANary.Core;

public sealed class Review
{
    public Session Session { get; }
    public IReadOnlyList<Entry> Timeline { get; }
    public IReadOnlyList<(long Start,long End)> Gaps { get; }
    public long CoveredMilliseconds => Session.Info.Duration - Gaps.Sum(g=>g.End-g.Start);
    public long Origin { get; }
    public long Duration => Math.Max(0,Session.Info.Duration-Origin);
    public Dictionary<SensorId, ScanRow> Sensors { get; }
    public Review(Session session)
    {
        Session=session;
        Timeline=session.Timeline.ToArray();
        Gaps=Intervals(Timeline,session.Info.Duration);
        Origin=Timeline.FirstOrDefault(i=>i.Row!=null)?.Ms ?? 0;
        Sensors=Timeline.Where(i=>i.Row?.Sensor!=null).GroupBy(i=>i.Row!.Sensor!).ToDictionary(g=>g.Key,
            g=>g.Select(i=>i.Row!).FirstOrDefault(r=>r.Number!=null) ?? g.First().Row!);
    }
    private static List<(long,long)> Intervals(IEnumerable<Entry> timeline,long duration)
    {
        List<(long,long)> intervals = [];
        long? start=null;
        foreach (var item in timeline)
        {
            if (item.Event=="gap_start") start=item.Ms;
            if (item.Event=="gap_end" && start is long ms)
            {
                intervals.Add((ms,item.Ms));
                start=null;
            }
        }
        if (start is long trailing) intervals.Add((trailing,duration));
        return intervals;
    }
    public List<(long Ms,double Value)> Range(SensorId sensor, long start, long end, string? target = null)
    {
        List<(long,double)> points = [];
        bool gap = false;
        foreach (var item in Timeline)
        {
            long ms = item.Ms-Origin;
            if (ms>end) break;
            if (item.Event=="gap_end") gap=false;
            if (item.Event=="gap_start")
            {
                gap=true;
                if (ms>=start) points.Add((ms,double.NaN));
            }
            if (ms<start || gap || item.Row is not {} row || row.Sensor!=sensor) continue;
            double value = row.HasSample ? row.Number ?? double.NaN : double.NaN;
            if (double.IsFinite(value) && target!=null && row.Unit!=target)
            {
                value=DisplayUnit.ConvertBetween(value,row.Unit,target);
            }
            points.Add((ms,value));
        }
        return points;
    }

    public static string Compare(ScanResult previous, ScanResult current)
    {
        static HashSet<(string Module,string Name,string? FaultCode)> Codes(ScanResult scan) =>
            scan.Rows.Where(r=>r.FaultCode!=null).Select(r=>(r.Module,r.Name,r.FaultCode)).ToHashSet();
        var before=Codes(previous);
        var after=Codes(current);
        List<string> lines = [];
        foreach (var code in before.Union(after))
        {
            var checks = current.Rows.Where(r=>r.Module==code.Module && r.Name==code.Name && r.Section=="Fault codes").ToList();
            var status = after.Contains(code) ? before.Contains(code) ? "Recurring" : "Newly observed"
                : !current.StandardPartial && current.Interruption==null && checks.Count>0 && checks.All(r=>r.State==ReadingState.Valid) ? "No longer detected" : "Unknown · incomplete coverage";
            lines.Add($"{code.Module}   {code.Name}   {code.FaultCode}   {status}");
        }
        foreach(var module in current.RespondingModules().Except(previous.RespondingModules())) lines.Add("New module   "+module);
        foreach(var module in previous.RespondingModules().Except(current.RespondingModules())) lines.Add("Previously detected   "+module);
        static IEnumerable<string> Issues(ScanResult s) => s.Rows.Where(r=>!r.HasSample)
            .Select(r=>$"{r.Module} {r.Section} {r.Name} {r.State}");
        if (previous.Partial!=current.Partial || !Issues(previous).ToHashSet().SetEquals(Issues(current))
            || !previous.Sensors.Select(r=>r.Sensor).ToHashSet().SetEquals(current.Sensors.Select(r=>r.Sensor)))
            lines.Add("Coverage changed");
        return string.Join(Environment.NewLine,lines);
    }
}
