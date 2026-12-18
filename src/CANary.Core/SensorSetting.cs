using System.Text.Json;
using System.Text.Json.Serialization;

namespace CANary.Core;

public record SensorSetting(SensorId Sensor, Priority Priority)
{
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
