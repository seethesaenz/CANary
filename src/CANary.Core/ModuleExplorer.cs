namespace CANary.Core;

public sealed record ModuleInfo(string Address, string System, string Label, string Identity, string State,
    int? FaultCount, ScanRow[] Rows, string Raw)
{
    public string Faults => FaultCount switch
    {
        null => "Fault count unknown",
        0 => "No codes · Standard OBD-II",
        _ => $"{FaultCount} standard fault records"
    };

    public string Coverage => $"Readings   {Rows.Count(r=>r.Sensor!=null && r.HasSample)}  ·  " +
        $"Monitor results   {Rows.Count(r=>r.Section=="Monitors")}";

    public string Details => string.Join(Environment.NewLine, Rows.Select(r =>
        $"{(r.Section==FordModule.Section ? "" : "Standard OBD-II   ·   ")}{r.Section}   ·   {r.Name}   ·   {r.Value}" +
        (r.State==ReadingState.Valid ? "" : $"   [{r.State}]")));
}

public static class ModuleExplorer
{
    public static bool Detected(ScanRow row) => row.Module is not ("EX" or "Unknown") &&
        row.State is ReadingState.Valid or ReadingState.Undecoded or ReadingState.Unsupported;

    public static List<ModuleInfo> Build(ScanResult scan, IEnumerable<Exchange> traffic)
    {
        bool ford = FordVehicle.Identify(scan.Rows)?.ReferenceTruck == true;
        var raw = traffic.ToArray();
        var addresses = scan.Connection.Responders.Union(scan.Connection.InvalidSources)
            .Union(scan.Rows.Select(r=>r.Module)).Where(id=>id is not ("EX" or "Unknown"));
        List<ModuleInfo> modules = [];
        foreach (var id in addresses)
        {
            var rows = scan.Rows.Where(r=>r.Module==id).ToArray();
            var enhanced = rows.FirstOrDefault(r=>r.Section==FordModule.Section);
            var target = ford && enhanced!=null ? FordModule.Targets.FirstOrDefault(m=>m.Response==id) : null;
            var ecu = rows.FirstOrDefault(r=>r.Name=="ECU name" && r.HasSample)?.Value;
            string identity = enhanced?.State switch
            {
                ReadingState.Valid => $"Ford enhanced · Software ID {enhanced.Value}",
                ReadingState.Undecoded => $"Ford enhanced · Undecoded {enhanced.Value}",
                null => "Standard OBD-II",
                _ => $"Ford enhanced · {enhanced.Value}"
            };
            var codes = rows.Where(r=>r.Section=="Fault codes").ToArray();
            bool complete = new[]{"Stored","Pending","Permanent"}.All(status=>
                codes.Any(r=>r.Name==status && r.State==ReadingState.Valid) &&
                !codes.Any(r=>r.Name==status && r.State!=ReadingState.Valid));
            bool seen = rows.Any(Detected) || scan.Connection.Support.ContainsKey(id);
            string state = enhanced?.State==ReadingState.NotDetected && !seen ? "Not detected" :
                !seen || rows.Any(r=>r.State is ReadingState.Invalid or ReadingState.NoData) ? "Read failed" :
                enhanced?.State==ReadingState.Unsupported ? "Responded · ID unsupported" : "Responded";
            string system = target?.System ?? (id is "7E8" or "7E9" ? "Powertrain" : "Other responders");
            string label = target?.Label ?? ecu ?? "Standard responder";
            if (target!=null && ecu!=null) identity += " · "+ecu;
            modules.Add(new(id,system,label,identity,state,
                complete ? codes.Count(r=>r.FaultCode!=null) : null,rows,RawFor(id,raw,target)));
        }
        return modules.OrderBy(m=>m.System=="Powertrain"?0:1).ThenBy(m=>m.System).ThenBy(m=>m.Address).ToList();
    }

    private static string RawFor(string id, Exchange[] traffic, FordModule? target)
    {
        List<string> entries = [];
        bool addressed = false;
        foreach (var raw in traffic)
        {
            if (raw.Command.StartsWith("ATSH",StringComparison.Ordinal))
                addressed = target!=null && raw.Command=="ATSH"+target.Request;
            if (raw.Command==FordModule.SoftwareNumber)
            {
                if (addressed) entries.Add($"{target!.Request} → {raw.Command}   {raw.Response.Trim()}");
                continue;
            }
            foreach (var line in raw.Response.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries))
                if (line.Replace(" ","").StartsWith(id,StringComparison.Ordinal))
                    entries.Add($"{raw.Command}   {line.Trim()}");
        }
        return entries.Count==0 ? "No matching response captured" : string.Join(Environment.NewLine,entries);
    }
}
