using CANary.Core;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CANary.Storage;

public static class Share
{
    private record Sample(long elapsed_ms,string module,string parameter,double? value,string unit,string status);
    private static string Module(string source) => Regex.IsMatch(source,@"\A(7E[89A-F]|18DAF1[0-9A-F]{2})\z")
        || FordModule.Targets.Any(m=>m.Response==source) ? source : "";
    private static string Unit(string unit) => unit is "rpm" or "°C" or "km/h" or "kPa" or "g/s" or "V"
        or "%" or "Pa" or "mph" or "°F" or "psi" or "lb/min" ? unit : "";
    private static string Status(ScanRow r) => r.State == ReadingState.NoData ? "no_data" : r.State.ToString().ToLowerInvariant();

    private static IEnumerable<Sample> Samples(Session session)
    {
        foreach (var i in session.Timeline)
        {
            if (i.Row is { Sensor: {} id } row)
                yield return new(i.Ms,Module(id.Module),$"01{id.Pid:X2}",row.HasSample ? row.Number : null,Unit(row.Unit),Status(row));
            else if (i.Event is "marker" or "gap_start" or "gap_end")
                yield return new(i.Ms,"","",null,"",session.Info.Decoder=="0.4" && i.Event.StartsWith("gap_") ? i.Event+"_inferred" : i.Event);
        }
    }

    public static string Csv(Session session) => "elapsed_ms,module,parameter,value,unit,status\r\n" +
        string.Join("\r\n",Samples(session).Select(s=>FormattableString.Invariant(
            $"{s.elapsed_ms},{s.module},{s.parameter},{s.value:R},{s.unit},{s.status}")));

    private static string? Code(string? value) =>
        value!=null && Regex.IsMatch(value,@"\A[PCBU][0-3][0-9A-F]{3}\z") ? value : null;

    private static string? Decoded(ScanRow row)
    {
        if (!row.HasSample) return null;
        if (row.Name=="Readiness" && Regex.IsMatch(row.Value,
            @"\A(?:MIL (?:on|off) · [0-9]{1,3} stored|This drive cycle)(?: · (?:Misfire|Fuel|Components|Catalyst|Heated catalyst|EVAP|Secondary air|A/C|O₂ sensor|O₂ heater|EGR|NMHC|NOx|Reserved|Boost|Exhaust sensor|PM filter) (?:ready|incomplete))*\z"))
            return row.Value;
        if (row.Section=="Monitors" && Regex.IsMatch(row.Value,
            @"\AScale [0-9A-F]{2} · Value [0-9A-F]{4} · Min [0-9A-F]{4} · Max [0-9A-F]{4}\z"))
            return row.Value;
        return null;
    }

    public static string Json(Session session, bool sensitive = false)
    {
        if (sensitive) return JsonSerializer.Serialize(session);
        return JsonSerializer.Serialize(new
        {
            session.Info.Incomplete, session.Info.Duration,
            Partial = session.Scan?.Partial,
            Coverage = session.Scan?.Rows.Where(r=>r.Section!="Vehicle").Select(r=>new
            {
                module=Module(r.Module), status=Status(r),
                section=r.Section is "Snapshot" or "Coverage" or "Monitors" or "Fault codes" or FordModule.Section ? r.Section :
                    r.Section.StartsWith("Freeze frame") ? "Freeze frame" : "Other",
                code=Code(r.FaultCode), trigger=Code(r.FrameTrigger), decoded=Decoded(r),
                test=r.Section=="Monitors" && Regex.IsMatch(r.Name,@"\AMonitor [0-9A-F]{2} · Test [0-9A-F]{2}\z") ? r.Name : null,
                category=r.Name is "Stored" or "Pending" or "Permanent" ? r.Name : null,
                parameter=r.Sensor?.Pid ?? r.FramePid, value=r.HasSample ? r.Number : null, unit=Unit(r.Unit)
            }),
            Readings=Samples(session)
        });
    }
}
