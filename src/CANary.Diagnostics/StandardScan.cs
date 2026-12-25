using CANary.Core;
using System.Buffers.Binary;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    public event Action<ScanRow>? Reading;

    public static ScanRow? Reinterpret(ScanRow original)
    {
        if (original.State != ReadingState.Undecoded || original.Sensor is not {} sensor ||
            original.Value.Length is 0 or > 8192 || original.Value.Length % 2 != 0 || !original.Value.All(Uri.IsHexDigit))
            return null;
        var row = Measurements.Sample(sensor.Module, sensor.Pid, Convert.FromHexString(original.Value));
        return row.State == ReadingState.Valid ? row with { Received = original.Received } : null;
    }

    public ScanResult Scan(CancellationToken token, bool discoverFord = false)
    {
        var connection = Connect(token);
        Progress?.Invoke(Stage.Scanning);
        var rows = new List<ScanRow>();
        string? interruption = null;
        bool identifyingFord = false;
        void Add(ScanRow row)
        {
            rows.Add(row);
            Reading?.Invoke(row);
        }

        try
        {
            foreach (var module in connection.InvalidSources)
                Add(new(module, "Coverage", "0100", "Invalid discovery reply", ReadingState.Invalid));
            ScanCodes(connection, Add, token);
            var frames = new Dictionary<string, string>();
            foreach (var (module, data) in Read("020200", connection.Responders, Add, token))
            {
                if (data.Length != 2)
                    Add(new(module, "Freeze frame", "Trigger", "Incomplete frame", ReadingState.Invalid));
                else if (data is [0, 0])
                    Add(new(module, "Freeze frame", "Frame 0", "No saved frame", FrameTrigger: "0000"));
                else
                {
                    string code = Measurements.CodeId(data[0], data[1]);
                    frames[module] = code;
                    Add(new(module, $"Freeze frame 0 · {code}", "Trigger", code, FrameTrigger: code));
                }
            }
            if (frames.Count > 0) Sample("02", frames.Keys, Add, token, frames: frames);
            Sample("01", connection.Responders, Add, token, connection.Support);
            Sample("09", connection.Responders, Add, token);
            Sample("06", connection.Responders, Add, token);
            if (discoverFord && FordVehicle.Identify(rows)?.ReferenceTruck == true && connection.Support.ContainsKey("7E8"))
            {
                identifyingFord = true;
                var standard = new ScanResult(connection,rows,null);
                DiscoverFord(standard.RespondingModules().ToHashSet(), Add, token);
            }
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
        {
            interruption = e is OperationCanceledException ? "Scan cancelled. Earlier results preserved." : e.Message;
            Add(new("EX", identifyingFord ? FordModule.Section : "Coverage", "Scan interrupted", interruption, ReadingState.Invalid));
        }
        return new(connection, rows, interruption);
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
                {
                    var code = Measurements.CodeId(payload[i], payload[i + 1]);
                    Add(new(module, "Fault codes", name, Describe(code), FaultCode: code));
                }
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
                void Failure(ScanRow error) => add(service == "01" && targets.Contains(error.Module)
                    && error.State != ReadingState.Unsupported ? error with { Sensor = new(error.Module, pid) } : error);
                foreach (var (module, data) in Read(Request(pid), targets, Failure, token))
                {
                    if (service == "09") add(Measurements.VehicleInfo(module, pid, data));
                    else if (service == "06")
                    {
                        foreach (var test in Measurements.Tests(module, pid, data)) add(test);
                    }
                    else if (frames != null)
                        add(Measurements.Decode(module, $"Freeze frame 0 · {frames[module]}", pid, data)
                            with { FramePid=pid, FrameTrigger=frames[module] });
                    else add(Measurements.Sample(module, pid, data));
                }
            }
            expected = Supporting(0);
        }
    }

    private static string Describe(string code)
    {
        return code switch
        {
            "P0302" => "P0302 · Cylinder 2 misfire detected",
            "P0700" => "P0700 · Transmission control system fault request",
            _ => code
        };
    }

    private IEnumerable<(string Module, byte[] Data)> Read(string command, IEnumerable<string> expected,
        Action<ScanRow> add, CancellationToken token, bool retry = true)
    {
        var lines = Ask(command, token);
        if (retry && lines is ["NO DATA"]) lines = Ask(command, token);
        var header = Convert.FromHexString(command);
        var replies = CanFrames.Decode(lines, header[0]);
        header[0] += 0x40;
        if (replies.ContainsKey("Unknown"))
            add(new("EX", "Coverage", command, "Unrecognized reply", ReadingState.Invalid));
        // Functional requests can reveal new responders even after PID discovery.
        var targets = expected.ToHashSet();
        if (command is "03" or "07" or "0A" or "020200" or "0600" or "0900")
        {
            foreach (var source in replies.Keys.Where(k => k != "Unknown"))
                if (targets.Add(source))
                    add(new(source, "Coverage", command, "Additional responder outside initial discovery", ReadingState.Invalid));
        }
        string label = command switch { "03" => "Stored", "07" => "Pending", "0A" => "Permanent", _ => command };
        string section = command.Length == 2 ? "Fault codes" : "Coverage";
        foreach (var module in targets)
        {
            if (!replies.TryGetValue(module, out var reply))
                add(new(module, section, label, "No response", ReadingState.NoData));
            else if (reply is [0x7F, var service, 0x11 or 0x12 or 0x31] && service == header[0] - 0x40)
                add(new(module, section, label, "Unsupported", ReadingState.Unsupported));
            else if (reply == null || !reply.AsSpan().StartsWith(header))
                add(new(module, section, label, "Invalid response", ReadingState.Invalid));
            else
                yield return (module, reply[header.Length..]);
        }
    }
}
