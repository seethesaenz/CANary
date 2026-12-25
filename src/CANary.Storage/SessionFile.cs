using CANary.Core;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text.Json;

namespace CANary.Storage;

public static class SessionFile
{
    private record Manifest(int Version, string Decoder, DateTimeOffset Started, string Kind, long Duration, bool Incomplete, Dictionary<string,string> Checksums, string? ObservedVin=null);
    private record Diagnostics(ScanResult? Scan, string? Report);
    private const string Header="manifest.json", Profile="vehicle.json", Results="diagnostics.json",
        Readings="readings.ndjson", Raw="raw.ndjson", Events="events.json";
    private static readonly string[] names = [Header,Profile,Results,Readings,Raw,Events];
    private const int Limit=256*1024*1024;

    public static void AtomicWrite(string path, Action<string> write)
    {
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try { write(temp); File.Move(temp,path,true); }
        finally { File.Delete(temp); }
    }

    public static void Write(string path, Session session) => AtomicWrite(path, temp =>
    {
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            var hashes = new Dictionary<string,string>();
            void Save(string name, Action<Stream> write)
            {
                using var output = zip.CreateEntry(name).Open();
                using var hash = SHA256.Create();
                using var stream = new CryptoStream(output,hash,CryptoStreamMode.Write);
                write(stream);
                stream.FlushFinalBlock();
                hashes[name] = Convert.ToHexString(hash.Hash!);
            }
            void Lines(string name, IEnumerable<Entry> data) => Save(name, stream =>
            {
                using var writer = new StreamWriter(stream,leaveOpen:true);
                foreach(var item in data) writer.WriteLine(JsonSerializer.Serialize(item));
            });
            var info = session.Info;
            Save(Profile,s=>JsonSerializer.Serialize(s,info.Vehicle));
            Save(Results,s=>JsonSerializer.Serialize(s,new Diagnostics(session.Scan,session.Report)));
            Lines(Readings,session.Items.Where(i=>i.Row!=null));
            Lines(Raw,session.Items.Where(i=>i.Raw!=null));
            Save(Events,s=>JsonSerializer.Serialize(s,session.Items.Where(i=>i.Event!=null)));
            using var header = zip.CreateEntry(Header).Open();
            JsonSerializer.Serialize(header,new Manifest(1,info.Decoder,info.Started,info.Kind,info.Duration,info.Incomplete,hashes,info.ObservedVin));
        }
        using var completed = ZipFile.OpenRead(temp);
        ValidateSize(completed,temp);
    });

    private static void ValidateSize(ZipArchive zip,string path)
    {
        if (new FileInfo(path).Length > Limit) throw new InvalidDataException("Backup too large.");
        if (zip.Entries.Count != names.Length || names.Any(n=>zip.GetEntry(n)==null)
            || zip.Entries.Any(e=>e.Length > Limit) || zip.Entries.Sum(e=>e.Length)>Limit)
            throw new InvalidDataException("Unexpected session contents.");
    }

    public static Session Open(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        ValidateSize(zip,path);
        T Read<T>(string name)
        {
            using var input = zip.GetEntry(name)!.Open();
            return JsonSerializer.Deserialize<T>(input) ?? throw new InvalidDataException();
        }
        var m = Read<Manifest>(Header);
        var vehicle = Read<Vehicle>(Profile);
        if (m.Version!=1 || string.IsNullOrWhiteSpace(m.Decoder) || string.IsNullOrWhiteSpace(m.Kind)
            || string.IsNullOrWhiteSpace(vehicle.Key) || string.IsNullOrWhiteSpace(vehicle.Name)
            || m.Duration is < 0 or > 31536000000)
            throw new InvalidDataException("Unsupported or invalid session.");
        foreach (var entry in zip.Entries.Where(e=>e.FullName!=Header))
        {
            using var stream = entry.Open();
            if (m.Checksums==null || !m.Checksums.TryGetValue(entry.FullName,out var checksum) ||
                Convert.ToHexString(SHA256.HashData(stream))!=checksum)
                throw new InvalidDataException("Session data damaged.");
        }
        var data = Read<Diagnostics>(Results);
        if ((m.Kind=="Scan") != (data.Scan!=null) || m.Kind is not ("Scan" or "Recording" or "Event" or "Idle evaluation"))
            throw new InvalidDataException("Session type does not match its contents.");
        static bool Bad(ScanRow r) => r == null || r.Module == null || r.Value == null || r.Name == null
            || r.Section == null || r.Unit == null || !Enum.IsDefined(r.State)
            || r.Sensor is { } s && (s.Module != r.Module || s.Pid is < 1 or > 255);
        if (data.Scan is {} scan && (scan.Rows == null || scan.Rows.Any(Bad)
            || scan.Connection is not {Support:not null, InvalidSources:not null}))
            throw new InvalidDataException("Invalid scan.");
        if (vehicle.Key.StartsWith("vin:",StringComparison.Ordinal) &&
            (vehicle.Key.Length!=21 || data.Scan!=null && !data.Scan.Vins.Any(v=>"vin:"+v.Value==vehicle.Key)))
            throw new InvalidDataException("Vehicle identity does not match scan.");
        var entries = Read<List<Entry>>(Events);
        if (entries.Any(i=>i == null || i.Ms<0 || i.Ms>m.Duration || i.Raw!=null || i.Row!=null
            || i.Event is not ("marker" or "note" or "gap_start" or "gap_end")))
            throw new InvalidDataException("Invalid event.");
        bool gap=false;
        foreach(var item in entries.OrderBy(i=>i.Ms))
        {
            if (item.Event=="gap_start" && gap || item.Event=="gap_end" && !gap)
                throw new InvalidDataException("Unexpected gap boundary.");
            if (item.Event is "gap_start" or "gap_end") gap=item.Event=="gap_start";
        }
        foreach(string name in new[]{Readings,Raw})
        {
            using var input = new StreamReader(zip.GetEntry(name)!.Open());
            long last = 0;
            while (input.ReadLine() is string line)
            {
                var item = JsonSerializer.Deserialize<Entry>(line);
                if (item == null || item.Ms < last || item.Ms > m.Duration || item.Event!=null ||
                    (name==Readings ? item.Raw!=null || item.Row?.Sensor==null || Bad(item.Row)
                              : item.Row!=null || item.Raw is not {Command:not null, Response:not null}))
                    throw new InvalidDataException("Invalid session entry.");
                last = item.Ms;
                entries.Add(item);
            }
        }
        return new(new(vehicle,m.Kind,m.Started,m.Duration,m.Incomplete,Decoder:m.Decoder,ObservedVin:m.ObservedVin),
            entries.OrderBy(i=>i.Ms).ToList(),data.Scan,data.Report);
    }
}
