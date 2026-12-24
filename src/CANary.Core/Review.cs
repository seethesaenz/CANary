namespace CANary.Core;

public sealed class Review(Session session)
{
    public Session Session => session;
    public long Origin { get; } = session.Items.FirstOrDefault(i=>i.Row != null)?.Ms ?? 0;
    public long Duration => Math.Max(0,session.Info.Duration-Origin);
    public Dictionary<SensorId, ScanRow> Sensors { get; } = session.Items.Where(i=>i.Row?.Sensor!=null)
        .GroupBy(i=>i.Row!.Sensor!).ToDictionary(g=>g.Key,g=>g.Select(i=>i.Row!).FirstOrDefault(r=>r.Number!=null) ?? g.First().Row!);

    public List<(long Ms,double Value)> Range(SensorId sensor, long start, long end, string? target = null)
    {
        List<(long,double)> points = [];
        bool gap = false;
        foreach (var item in session.Items)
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
                var direct = DisplayUnit.For(row.Unit,true);
                var reverse = DisplayUnit.For(target,true);
                if (direct.Label==target) value=direct.Convert(value);
                else if (reverse.Label==row.Unit) value=(value-reverse.Offset)/reverse.Scale;
                else throw new InvalidDataException("Incompatible units");
            }
            points.Add((ms,value));
        }
        return points;
    }

    public static string Compare(ScanResult previous, ScanResult current)
    {
        static HashSet<(string Module,string Name,string? FaultCode)> Codes(ScanResult scan) =>
            scan.Rows.Where(r=>r.FaultCode!=null).Select(r=>(r.Module,r.Name,r.FaultCode)).ToHashSet();
        static HashSet<string> Modules(ScanResult scan) =>
            scan.Connection.Responders.Concat(scan.Rows.Where(r=>r.Module!="EX").Select(r=>r.Module)).ToHashSet();
        var before=Codes(previous);
        var after=Codes(current);
        List<string> lines = [];
        foreach (var code in before.Union(after))
        {
            var checks = current.Rows.Where(r=>r.Module==code.Module && r.Name==code.Name && r.Section=="Fault codes").ToList();
            var status = after.Contains(code) ? before.Contains(code) ? "Recurring" : "Newly observed"
                : checks.Count>0 && checks.All(r=>r.State==ReadingState.Valid) ? "No longer detected" : "Unknown · incomplete coverage";
            lines.Add($"{code.Module}   {code.Name}   {code.FaultCode}   {status}");
        }
        foreach(var module in Modules(current).Except(Modules(previous))) lines.Add("New module   "+module);
        foreach(var module in Modules(previous).Except(Modules(current))) lines.Add("Previously detected   "+module);
        static IEnumerable<string> Issues(ScanResult s) => s.Rows.Where(r=>!r.HasSample)
            .Select(r=>$"{r.Module} {r.Section} {r.Name} {r.State}");
        if (previous.Partial!=current.Partial || !Issues(previous).ToHashSet().SetEquals(Issues(current))
            || !previous.Sensors.Select(r=>r.Sensor).ToHashSet().SetEquals(current.Sensors.Select(r=>r.Sensor)))
            lines.Add("Coverage changed");
        return string.Join(Environment.NewLine,lines);
    }
}
