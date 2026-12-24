using CANary.Core;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CANary.Storage;

public static class Share
{
    private record Sample(long elapsed_ms,string module,string parameter,double? value,string unit,string status);
    private static string Module(string source) => Regex.IsMatch(source,@"\A(7E[89A-F]|18DAF1[0-9A-F]{2})\z") ? source : "";
    private static string Unit(string unit) => unit is "rpm" or "°C" or "km/h" or "kPa" or "g/s" or "V"
        or "%" or "Pa" or "mph" or "°F" or "psi" or "lb/min" ? unit : "";
    private static string Status(ScanRow r) => r.State == ReadingState.NoData ? "no_data" : r.State.ToString().ToLowerInvariant();

    private static IEnumerable<Sample> Samples(Session session)
    {
        if (session.Scan is {} scan)
            foreach (var r in scan.Sensors)
                yield return new(Math.Max(0,(long)(r.Received-session.Info.Started).TotalMilliseconds),Module(r.Module),
                    $"01{r.Sensor!.Pid:X2}",r.HasSample ? r.Number : null,Unit(r.Unit),Status(r));
        foreach (var i in session.Items)
        {
            if (i.Row is { Sensor: {} id } row)
                yield return new(i.Ms,Module(id.Module),$"01{id.Pid:X2}",row.HasSample ? row.Number : null,Unit(row.Unit),Status(row));
            else if (i.Event is "marker" or "gap_start" or "gap_end")
                yield return new(i.Ms,"","",null,"",i.Event);
        }
    }

    public static string Csv(Session session) => "elapsed_ms,module,parameter,value,unit,status\r\n" +
        string.Join("\r\n",Samples(session).Select(s=>FormattableString.Invariant(
            $"{s.elapsed_ms},{s.module},{s.parameter},{s.value:R},{s.unit},{s.status}")));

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
                section=r.Section is "Snapshot" or "Coverage" or "Monitors" or "Fault codes" ? r.Section :
                    r.Section.StartsWith("Freeze frame") ? "Freeze frame" : "Other",
                code=r.FaultCode is {} code && Regex.IsMatch(code,@"\A[PCBU][0-3][\dA-F]{3}\z") ? code : null,
                category=r.Name is "Stored" or "Pending" or "Permanent" ? r.Name : null,
                parameter=r.Sensor?.Pid, value=r.Number, unit=Unit(r.Unit)
            }),
            Readings=Samples(session)
        });
    }
}
