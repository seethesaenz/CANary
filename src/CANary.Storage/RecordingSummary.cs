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
        text.AppendLine($"{(info.Incomplete ? "Incomplete" : "Finalized")} · {info.Duration/1000d:0.###} s elapsed · {covered/1000d:0.###} s outside recorded gaps");
        foreach (var (start,end) in review.Gaps)
            text.AppendLine($"{(info.Decoder=="0.4" ? "Inferred interruption" : "Interruption")} {start/1000d:0.###}–{end/1000d:0.###} s ({(end-start)/1000d:0.###} s)");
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
        bool simulator=info.Vehicle.Key=="simulator";
        var scans=history.List().Where(s=>s.Vehicle.Key==info.Vehicle.Key && s.Kind=="Scan").ToList();
        var earlier=scans.Where(s=>s.Started.AddMilliseconds(s.Duration)<=info.Started)
            .OrderByDescending(s=>s.Started.AddMilliseconds(s.Duration));
        var earlierCandidate=earlier.Select(s=>history.Open(s.Id)).FirstOrDefault();
        string? UniqueVin(ScanResult? scan) =>
            scan?.Vins.Select(v=>v.Value).Distinct().ToArray() is [var vin] ? vin : null;
        string? observed=info.ObservedVin;
        if (observed==null && info.Decoder=="0.4") observed=UniqueVin(earlierCandidate?.Scan);
        if (info.Decoder=="0.4" && observed!=null) text.AppendLine("Recording identity inferred from the preceding scan and saved profile.");
        bool known=observed!=null && (simulator || info.Vehicle.Key=="vin:"+observed);
        bool Matches(Session candidate) => known && UniqueVin(candidate.Scan)==observed;
        var before=known && earlierCandidate!=null && Matches(earlierCandidate) ? earlierCandidate :
            known ? earlier.Skip(1).Select(s=>history.Open(s.Id)).FirstOrDefault(Matches) : null;
        if (!known) text.AppendLine("Vehicle identity uncertain. Scan comparison unavailable.");
        var after=known ? scans.Where(s=>s.Started>=info.Started.AddMilliseconds(info.Duration))
            .OrderBy(s=>s.Started).Select(s=>history.Open(s.Id)).FirstOrDefault(Matches) : null;
        ScanResult? Describe(Session? match,string location)
        {
            if (match?.Scan is not {} scan) { text.AppendLine($"No eligible {location} scan."); return null; }
            text.AppendLine($"{location} scan {match.Info.Started:O} · {(match.Info.Incomplete || scan.Partial ? "partial" : "complete")} coverage");
            foreach (var code in scan.Rows.Where(r=>r.FaultCode!=null))
                text.AppendLine($"{code.Module} {code.Name} · {code.FaultCode}");
            foreach(var row in scan.Rows.Where(r=>r.Section=="Snapshot" && r.Sensor?.Pid==1 && r.HasSample))
                text.AppendLine($"{row.Module} readiness · {row.Value}");
            return scan;
        }
        var previous=Describe(known ? before : null,"earlier");
        var next=Describe(after,"follow-up");
        if (previous!=null && next!=null) text.AppendLine(Review.Compare(previous,next));
        return new(text.ToString(),after==null);
    }
}
