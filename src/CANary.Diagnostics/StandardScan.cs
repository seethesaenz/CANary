using CANary.Core;
using System.Buffers.Binary;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    public event Action<ScanRow>? Reading;

    public ScanResult Scan(CancellationToken token)
    {
        var connection = Connect(token);
        Progress?.Invoke(Stage.Scanning);
        var rows = new List<ScanRow>();
        void Add(ScanRow row)
        {
            rows.Add(row);
            Reading?.Invoke(row);
        }

        try
        {
            ScanCodes(connection, Add, token);
            var frames = new Dictionary<string, string>();
            foreach (var (module, data) in Read("020200", connection.Responders, Add, token))
            {
                if (data.Length != 2)
                    Add(new(module, "Freeze frame", "Trigger", "Incomplete frame", ReadingState.Invalid));
                else if (data is [0, 0])
                    Add(new(module, "Freeze frame", "Frame 0", "No saved frame"));
                else
                {
                    string code = Code(data[0], data[1]);
                    frames[module] = $"Freeze frame 0 · {code[..5]}";
                    Add(new(module, frames[module], "Trigger", code));
                }
            }
            if (frames.Count > 0) Sample("02", frames.Keys, Add, token, frames: frames);
            Sample("01", connection.Responders, Add, token, connection.Support);
            Sample("09", connection.Responders, Add, token);
            Sample("06", connection.Responders, Add, token);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException)
        {
            Add(new("EX", "Coverage", "Scan interrupted", e.Message, ReadingState.Invalid));
        }
        return new(connection, rows);
    }

    private void ScanCodes(Connection connection, Action<ScanRow> Add, CancellationToken token)
    {
        foreach (var (request, name) in new[] { ("03", "Stored"), ("07", "Pending"), ("0A", "Permanent") })
        {
            foreach (var (module, payload) in Read(request, connection.Responders, Add, token))
            {
                if (payload.Length == 0 || payload.Length != 1 + 2 * payload[0] ||
                    payload.Skip(1).Chunk(2).Any(pair => pair is [0, 0]))
                {
                    Add(new(module, "Fault codes", name, "Invalid code count", ReadingState.Invalid));
                    continue;
                }
                if (payload[0] == 0) Add(new(module, "Fault codes", name, "No codes"));
                for (int i = 1; i < payload.Length; i += 2)
                    Add(new(module, "Fault codes", name, Code(payload[i], payload[i + 1])));
            }
        }
    }

    private void Sample(string service, IEnumerable<string> sources, Action<ScanRow> add,
        CancellationToken token, Dictionary<string, uint>? initial = null, Dictionary<string, string>? frames = null)
    {
        string Request(int pid) => $"{service}{pid:X2}" + (service == "02" ? "00" : "");
        var expected = sources.ToArray();
        for (int page = 0; page <= 0xE0 && expected.Length > 0; page += 32)
        {
            var masks = page == 0 && initial != null ? initial : new Dictionary<string, uint>();
            if (masks.Count == 0)
            {
                foreach (var (module, data) in Read(Request(page), expected, add, token))
                {
                    if (data.Length == 4) masks[module] = BinaryPrimitives.ReadUInt32BigEndian(data);
                    else add(new(module, "Coverage", Request(page), "Invalid support bitmap", ReadingState.Invalid));
                }
            }
            string[] Supporting(int bit) => masks.Where(m => (m.Value & (1u << bit)) != 0).Select(m => m.Key).ToArray();
            for (int offset = 1; offset < 32; offset++)
            {
                int pid = page + offset;
                if (pid == 2 && service == "02") continue;
                var targets = Supporting(32 - offset);
                if (targets.Length == 0) continue;
                foreach (var (module, data) in Read(Request(pid), targets, add, token))
                {
                    if (service == "09") add(Measurements.VehicleInfo(module, pid, data));
                    else if (service == "06")
                    {
                        foreach (var test in Measurements.Tests(module, pid, data)) add(test);
                    }
                    else add(Measurements.Decode(module, frames?[module] ?? "Snapshot", pid, data));
                }
            }
            expected = Supporting(0);
        }
    }

    private static string Code(byte high, byte low)
    {
        var code = $"{"PCBU"[high >> 6]}{high & 63:X2}{low:X2}";
        return code switch
        {
            "P0302" => "P0302 · Cylinder 2 misfire detected",
            "P0700" => "P0700 · Transmission control system fault request",
            _ => code
        };
    }

    private IEnumerable<(string Module, byte[] Data)> Read(string command, IEnumerable<string> expected,
        Action<ScanRow> add, CancellationToken token)
    {
        var lines = Ask(command, token);
        if (lines is ["NO DATA"]) lines = Ask(command, token);
        var replies = CanFrames.Decode(lines);
        var header = Convert.FromHexString(command);
        header[0] += 0x40;
        if (replies.ContainsKey("Unknown"))
            add(new("EX", "Coverage", command, "Unrecognized reply", ReadingState.Invalid));
        foreach (var module in expected)
        {
            if (!replies.TryGetValue(module, out var reply))
                add(new(module, "Coverage", command, "No response", ReadingState.NoData));
            else if (reply is [0x7F, var service, 0x11 or 0x12 or 0x31] && service == header[0] - 0x40)
                add(new(module, "Coverage", command, "Unsupported", ReadingState.Unsupported));
            else if (reply == null || !reply.AsSpan().StartsWith(header))
                add(new(module, "Coverage", command, "Invalid response", ReadingState.Invalid));
            else
                yield return (module, reply[header.Length..]);
        }
    }
}
