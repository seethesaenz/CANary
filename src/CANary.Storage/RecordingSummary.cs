using System.Text;
using CANary.Core;

namespace CANary.Storage;

public sealed record RecordingSummary(string Text, bool MissingFollowUp)
{
    public static RecordingSummary Build(Review review, History history)
    {
        var session=review.Session;
        var info=session.Info;
        var covered=review.CoveredMilliseconds;
        var text=new StringBuilder();
        text.AppendLine($"{(info.Incomplete ? "Incomplete" : "Finalized")} · {info.Duration/1000d:0.###} s elapsed · {covered/1000d:0.###} s outside confirmed gaps");
        foreach (var (start,end) in review.Gaps)
            text.AppendLine($"Interruption {start/1000d:0.###}–{end/1000d:0.###} s ({(end-start)/1000d:0.###} s)");
        var timeline=review.Timeline;
        var samples=timeline.Where(i=>i.Row is { HasSample:true, Sensor:not null }).ToLookup(i=>i.Row!.Sensor!);
        foreach (var (id,sensor) in review.Sensors)
        {
            var rows=samples[id].Select(i=>i.Row!).ToList();
            var numbers=rows.Where(r=>r.Unit==sensor.Unit && r.Number.HasValue).Select(r=>r.Number!.Value).ToList();
            var stats=numbers.Count==0 ? "" : $" · min {numbers.Min():0.###}, max {numbers.Max():0.###}, mean {numbers.Average():0.###} {sensor.Unit} ({numbers.Count} numeric)";
            var rate=covered>0 ? $"{rows.Count*1000d/covered:0.##} Hz" : "rate unavailable";
            text.AppendLine($"{id.Module} / {id.Pid:X2} {sensor.Name} · {rows.Count} samples · {rate}{stats}");
        }
        foreach (int pid in new[]{6,7,8,9,0x2E,0x54})
            if (!samples.Any(g=>g.Key.Pid==pid)) text.AppendLine($"No observations for PID {pid:X2}.");
        int active=samples.Where(g=>g.Key.Pid==0x2E).SelectMany(g=>g).Count(i=>i.Row!.Number>0);
        text.AppendLine($"{active} positive commanded purge samples. These readings alone cannot establish leak status.");
        var pressures=new Dictionary<SensorId,Entry>();
        var estimates=new Dictionary<string,string>();
        foreach (var item in timeline)
        {
            if (item.Event=="gap_start") pressures.Clear();
            if (item.Row?.Sensor is not {Pid:0x0B or 0x33} key) continue;
            pressures.Remove(key);
            if (item.Row is not {State:ReadingState.Valid, Unit:"kPa",Number:double value}) continue;
            pressures[key]=item;
            if (!pressures.TryGetValue(new(key.Module,key.Pid==0x0B ? 0x33 : 0x0B),out var other) || item.Ms-other.Ms>1000) continue;
            double diff=(value-other.Row!.Number!.Value)*(key.Pid==0x0B ? 1 : -1);
            estimates[key.Module]=$"{key.Module} MAP minus BARO estimate {diff:0.##} kPa at {item.Ms/1000d:0.###} s · inputs {item.Ms-other.Ms} ms apart";
        }
        foreach(var estimate in estimates.Values) text.AppendLine(estimate);
        var known=info.Vehicle.Key.StartsWith("vin:",StringComparison.Ordinal) || info.Vehicle.Key=="simulator";
        if (!known) text.AppendLine("Vehicle identity uncertain. Scan comparison unavailable.");
        var scans=known ? history.List().Where(s=>s.Vehicle.Key==info.Vehicle.Key && s.Kind=="Scan").ToList() : [];
        var before=scans.Where(s=>s.Started.AddMilliseconds(s.Duration)<=info.Started).MaxBy(s=>s.Started.AddMilliseconds(s.Duration));
        var after=scans.Where(s=>s.Started>=info.Started.AddMilliseconds(info.Duration)).MinBy(s=>s.Started);
        ScanResult? Describe(SessionInfo? match,string location)
        {
            if (match==null) { text.AppendLine($"No eligible {location} scan."); return null; }
            var scan=history.Open(match.Id).Scan;
            text.AppendLine($"{location} scan {match.Started:O} · {(match.Incomplete || scan?.Partial!=false ? "partial" : "complete")} coverage");
            foreach(var row in scan?.Rows.Where(r=>r.Section=="Snapshot" && r.Sensor?.Pid==1 && r.HasSample) ?? [])
                text.AppendLine($"{row.Module} readiness · {row.Value}");
            return scan;
        }
        var previous=Describe(before,"earlier");
        var next=Describe(after,"follow-up");
        if (previous!=null && next!=null) text.AppendLine(Review.Compare(previous,next));
        return new(text.ToString(),after==null);
    }
}
