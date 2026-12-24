using CANary.Core;
using System.Text;

namespace CANary.Diagnostics;

internal static class Measurements
{
    public static string CodeId(byte high, byte low) => $"{"PCBU"[high >> 6]}{high & 63:X2}{low:X2}";

    public static ScanRow VehicleInfo(string module, int pid, byte[] data)
    {
        const string section = "Vehicle";
        if (pid == 2)
        {
            if (data.Length != 18 || data[0] != 1 ||
                data.Skip(1).Any(b => !"0123456789ABCDEFGHJKLMNPRSTUVWXYZ".Contains((char)b)))
                return new(module, section, "VIN", "Invalid VIN response", ReadingState.Invalid);
            return new(module, section, "VIN", Encoding.ASCII.GetString(data, 1, 17));
        }
        if (pid is 4 or 6 or 10)
        {
            int width = pid == 6 ? 4 : pid == 4 ? 16 : 20;
            var name = pid == 6 ? "Calibration check" : pid == 4 ? "Calibration ID" : "ECU name";
            if (data.Length <= 1 || data.Length != 1 + data[0] * width)
                return new(module, section, name, "Invalid length", ReadingState.Invalid);
            var parts = data.Skip(1).Chunk(width).Select(bytes => pid == 6
                ? Convert.ToHexString(bytes) : Encoding.ASCII.GetString(bytes).Trim('\0', ' '));
            return new(module, section, name, string.Join(", ", parts));
        }
        return new(module, section, $"Info {pid:X2}", Convert.ToHexString(data), ReadingState.Undecoded);
    }

    public static IEnumerable<ScanRow> Tests(string module, int mid, byte[] data)
    {
        // Each nine-byte record repeats the monitor ID. Read already consumed the first ID.
        byte[] records = [(byte)mid, .. data];
        foreach (var record in records.Chunk(9))
        {
            if (record.Length != 9 || record[0] != mid)
            {
                yield return new(module, "Monitors", $"Monitor {mid:X2}", "Invalid test record", ReadingState.Invalid);
                yield break;
            }
            yield return new(module, "Monitors", $"Monitor {mid:X2} · Test {record[1]:X2}",
                $"Scale {record[2]:X2} · Value {Convert.ToHexString(record, 3, 2)} · Min {Convert.ToHexString(record, 5, 2)} · Max {Convert.ToHexString(record, 7, 2)}",
                ReadingState.Undecoded);
        }
    }

    public static ScanRow Sample(string module, int pid, byte[] data) =>
        Decode(module, "Snapshot", pid, data) with { Sensor = new(module, pid) };

    public static ScanRow Decode(string module, string section, int pid, byte[] data)
    {
        var name = $"PID {pid:X2}";
        ScanRow Value(string label, string text) => new(module, section, label, text);
        ScanRow Numeric(string label, double number, string unit, string format = "0.##") =>
            new(module, section, label, number.ToString(format) + (unit == "%" ? "" : " ") + unit)
            { Number = number, Unit = unit };
        return (pid, data) switch
        {
            (0x02, [0, 0]) => Value("Freeze frame trigger", "None"),
            (0x02, [var a, var b]) => Value("Freeze frame trigger", CodeId(a, b)),
            (0x01 or 0x41, [var a, var b, var c, var d]) =>
                Value("Readiness", Readiness(pid, a, b, c, d)),
            (0x03, [2, 0]) => Value("Fuel system", "Closed loop · oxygen sensor feedback"),
            (0x04, [var a]) => Numeric("Engine load", 100.0 * a / 255, "%", "F1"),
            (0x05, [var a]) => Numeric("Coolant", a - 40, "°C"),
            (>= 6 and <= 9, [var a]) => Numeric(
                $"{(pid % 2 == 0 ? "Short" : "Long")}-term fuel trim · Bank {(pid < 8 ? 1 : 2)}",
                (a - 128) * 100.0 / 128, "%"),
            (0x0B, [var a]) => Numeric("Intake pressure", a, "kPa"),
            (0x0C, [var a, var b]) => Numeric("Engine speed", (256 * a + b) / 4.0, "rpm"),
            (0x0D, [var a]) => Numeric("Vehicle speed", a, "km/h"),
            (0x0F, [var a]) => Numeric("Intake air", a - 40, "°C"),
            (0x10, [var a, var b]) => Numeric("Air flow", (256 * a + b) / 100.0, "g/s", "F2"),
            (0x11, [var a]) => Numeric("Throttle", 100.0 * a / 255, "%", "F1"),
            (0x2E, [var a]) => Numeric("Commanded purge", 100.0 * a / 255, "%", "F1"),
            (0x33, [var a]) => Numeric("Barometric pressure", a, "kPa"),
            (0x54, [_, _]) => Numeric("EVAP vapor pressure", System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(data), "Pa"),
            (0x2E or 0x33 or 0x54, _) => new(module, section, name, "Invalid length", ReadingState.Invalid),
            (0x2F, [var a]) => Numeric("Fuel level", 100.0 * a / 255, "%", "F1"),
            (0x42, [var a, var b]) => Numeric("Module voltage", (256 * a + b) / 1000.0, "V", "F3"),
            (0x01 or 0x02 or 0x04 or 0x05 or >= 6 and <= 9 or 0x0B or 0x0C or 0x0D or 0x0F or 0x10 or 0x11 or 0x2F or 0x41 or 0x42, _) or (_, []) =>
                new(module, section, name, "Invalid length", ReadingState.Invalid),
            _ => new(module, section, name, Convert.ToHexString(data), ReadingState.Undecoded)
        };
    }

    private static string Readiness(int pid, byte a, byte b, byte c, byte d)
    {
        var result = new List<string>();
        if (pid == 1) result.Add($"MIL {((a & 128) != 0 ? "on" : "off")} · {a & 127} stored");
        else result.Add("This drive cycle");
        string[] names = (b & 8) == 0
            ? ["Catalyst", "Heated catalyst", "EVAP", "Secondary air", "A/C", "O₂ sensor", "O₂ heater", "EGR"]
            : ["NMHC", "NOx", "Reserved", "Boost", "Reserved", "Exhaust sensor", "PM filter", "EGR"];
        void Monitors(string[] labels, int available, int incomplete)
        {
            for (int i = 0; i < labels.Length; i++)
                if ((available & (1 << i)) != 0)
                    result.Add(labels[i] + ((incomplete & (1 << i)) != 0 ? " incomplete" : " ready"));
        }
        Monitors(["Misfire", "Fuel", "Components"], b, b >> 4);
        Monitors(names, c, d);
        return string.Join(" · ", result);
    }
}
