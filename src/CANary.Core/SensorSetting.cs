using System.Text.Json;
using System.Text.Json.Serialization;

namespace CANary.Core;

public record SensorSetting(SensorId Sensor, Priority Priority)
{
    public static readonly IReadOnlyList<int> EvapPids =
        Array.AsReadOnly(new[] { 0x2E,0x54,0x0C,0x0B,0x0D,0x03,0x06,0x07,0x08,0x09,0x05,0x2F,0x33 });

    public static IEnumerable<SensorSetting> Evap(IEnumerable<SensorId> supported) =>
        supported.Where(s=>EvapPids.Contains(s.Pid)).OrderBy(s=>s.Pid is 0x2E or 0x54 ? 0 : 1)
            .Select(s=>new SensorSetting(s,s.Pid is 0x2E or 0x54 ? Priority.High :
                s.Pid is 0x0C or 0x0B ? Priority.Medium : Priority.Low));

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter<Priority>(allowIntegerValues: false) }
    };

    public static void Save(string path, IEnumerable<SensorSetting> settings)
    {
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static Dictionary<SensorId, Priority> Load(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 262144) throw new JsonException();
        var settings = JsonSerializer.Deserialize<SensorSetting[]>(file, Json);
        if (settings is not { Length: > 0 } || settings.Any(s => s?.Sensor == null || !Enum.IsDefined(s.Priority)))
            throw new JsonException();
        return settings.ToDictionary(s => s.Sensor, s => s.Priority);
    }
}
