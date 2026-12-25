using System.Text.RegularExpressions;

namespace CANary.Diagnostics;

internal static class CanFrames
{
    public static Dictionary<string, byte[]?> Decode(string[] lines, byte service, string? physical = null)
    {
        var groups = new Dictionary<string, List<byte[]>>();
        foreach (var line in lines)
        {
            if (line is "SEARCHING..." or "NO DATA") continue;
            var match = Regex.Match(line.Replace(" ", ""), @"^(18DAF1[0-9A-F]{2}|[0-9A-F]{3})(.*)$");
            var id = match.Groups[1].Value;
            var expected = physical != null ? id == physical : id.Length == 8 ||
                id.Length == 3 && id.StartsWith("7E", StringComparison.Ordinal) && id[2] >= '8';
            var module = expected ? id : "Unknown";
            var data = expected ? match.Groups[2].Value : "";
            if (!groups.TryGetValue(module, out var frames)) groups[module] = frames = [];
            byte[] bytes = Regex.IsMatch(data, @"^(?:[0-9A-F]{2}){2,8}$") ? Convert.FromHexString(data) : [];
            // A pending reply precedes the final payload in the same prompt-delimited exchange.
            if (frames.Count == 0 && bytes is [3, 0x7F, var pending, 0x78, ..] && pending == service) continue;
            frames.Add(bytes);
        }
        return groups.ToDictionary(g => g.Key, g => Assemble(g.Value));
    }

    private static byte[]? Assemble(List<byte[]> frames)
    {
        if (frames.Count == 0) return null;
        var first = frames[0];
        if (first.Length == 0) return null;
        if (first[0] is >= 1 and <= 7)
            return frames.Count == 1 && first[0] < first.Length ? first[1..(1 + first[0])] : null;

        // ISO-TP first frames carry a 12-bit length, then six payload bytes.
        if (first.Length != 8 || (first[0] >> 4) != 1) return null;
        int size = ((first[0] & 15) << 8) | first[1];
        if (size <= 7) return null;
        var payload = new byte[size];
        first.AsSpan(2).CopyTo(payload);
        int offset = 6;
        for (int i = 1; i < frames.Count; i++)
        {
            var frame = frames[i];
            int take = Math.Min(7, size - offset);
            if (take == 0 || frame.Length <= take || frame[0] != (0x20 | (i & 15))) return null;
            frame.AsSpan(1, take).CopyTo(payload.AsSpan(offset));
            offset += take;
        }
        return offset == size ? payload : null;
    }
}
