using CANary.Core;
using System.IO.Compression;
using System.Text.Json;

namespace CANary.Storage;

public static class SessionFile
{
    private record Manifest(int Version, string Decoder, DateTimeOffset Started, string Kind, long Duration, bool Incomplete);
    private record Diagnostics(ScanResult? Scan, string? Report);
    private static readonly string[] names = ["manifest.json","vehicle.json","diagnostics.json","readings.ndjson","raw.ndjson","events.json"];

    public static void AtomicWrite(string path, Action<string> write)
    {
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try { write(temp); File.Move(temp,path,true); }
        finally { File.Delete(temp); }
    }

    public static void Write(string path, Session session) => AtomicWrite(path, temp =>
    {
        using var zip = ZipFile.Open(temp, ZipArchiveMode.Create);
        void Save(int index, object data)
        {
            using var output = zip.CreateEntry(names[index]).Open();
            JsonSerializer.Serialize(output,data);
        }
        void Lines(int index, IEnumerable<Entry> data)
        {
            using var writer = new StreamWriter(zip.CreateEntry(names[index]).Open());
            foreach (var item in data) writer.WriteLine(JsonSerializer.Serialize(item));
        }
        var info = session.Info;
        Save(0,new Manifest(1,info.Decoder,info.Started,info.Kind,info.Duration,info.Incomplete));
        Save(1,info.Vehicle);
        Save(2,new Diagnostics(session.Scan,session.Report));
        Lines(3,session.Items.Where(i=>i.Row!=null));
        Lines(4,session.Items.Where(i=>i.Raw!=null));
        Save(5,session.Items.Where(i=>i.Event!=null));
    });

    public static Session Open(string path)
    {
        const int limit = 256 * 1024 * 1024;
        if (new FileInfo(path).Length > limit) throw new InvalidDataException("Backup too large.");
        using var zip = ZipFile.OpenRead(path);
        if (zip.Entries.Count != names.Length || names.Any(n=>zip.GetEntry(n)==null)
            || zip.Entries.Any(e=>e.Length > limit) || zip.Entries.Sum(e=>e.Length)>limit)
            throw new InvalidDataException("Unexpected session contents.");
        T Read<T>(int index)
        {
            using var input = zip.GetEntry(names[index])!.Open();
            return JsonSerializer.Deserialize<T>(input) ?? throw new InvalidDataException();
        }
        var m = Read<Manifest>(0);
        var vehicle = Read<Vehicle>(1);
        if (m.Version!=1 || string.IsNullOrWhiteSpace(m.Decoder) || string.IsNullOrWhiteSpace(m.Kind)
            || string.IsNullOrWhiteSpace(vehicle.Key) || string.IsNullOrWhiteSpace(vehicle.Name)
            || m.Duration is < 0 or > 31536000000)
            throw new InvalidDataException("Unsupported or invalid session.");
        var data = Read<Diagnostics>(2);
        static bool Bad(ScanRow r) => r == null || r.Module == null || r.Value == null || r.Name == null
            || r.Section == null || r.Unit == null || !Enum.IsDefined(r.State)
            || r.Sensor is { } s && (s.Module != r.Module || s.Pid is < 1 or > 255);
        if (data.Scan is {} scan && (scan.Rows == null || scan.Rows.Any(Bad)
            || scan.Connection is not {Support:not null, InvalidSources:not null}))
            throw new InvalidDataException("Invalid scan.");
        var entries = Read<List<Entry>>(5);
        if (entries.Any(i=>i == null || i.Ms<0 || i.Ms>m.Duration || i.Raw!=null || i.Row!=null
            || i.Event is not ("marker" or "note" or "gap_start" or "gap_end")))
            throw new InvalidDataException("Invalid event.");
        foreach(int index in new[]{3,4})
        {
            using var input = new StreamReader(zip.GetEntry(names[index])!.Open());
            long last = 0;
            while (input.ReadLine() is string line)
            {
                var item = JsonSerializer.Deserialize<Entry>(line);
                if (item == null || item.Ms < last || item.Ms > m.Duration || item.Event!=null ||
                    (index==3 ? item.Raw!=null || item.Row?.Sensor==null || Bad(item.Row)
                              : item.Row!=null || item.Raw is not {Command:not null, Response:not null}))
                    throw new InvalidDataException("Invalid session entry.");
                last = item.Ms;
                entries.Add(item);
            }
        }
        return new(new(vehicle,m.Kind,m.Started,m.Duration,m.Incomplete,Decoder:m.Decoder),
            entries.OrderBy(i=>i.Ms).ToList(),data.Scan,data.Report);
    }
}
