using System.Text.RegularExpressions;
using System.Buffers.Binary;
using CANary.Core;

namespace CANary.Diagnostics;

public abstract partial class Adapter : IDisposable
{
    public event Action<Stage>? Progress;
    public event Action<string, string>? Exchange;
    public event Action<Exchange>? Traffic;

    protected abstract string Transfer(string frame, int timeoutMs, CancellationToken token);
    public abstract void Dispose();

    public static string Frame(string command) => command switch
    {
        "STDI" or "STI" or "ATWS" or "ATE0" or "ATL0" or "ATS1" or "ATH1" or
        "ATCAF1" or "ATM0" or "ATSP0" or "03" or "07" or "0A" => command + "\r",
        _ when FordSetup.Contains(command) => command + "\r",
        _ when Regex.IsMatch(command, @"\A(?:0[169][0-9A-F]{2}|02[0-9A-F]{2}00)\z") => command + "\r",
        _ => throw new ArgumentException("Command outside the read-only allowlist.", nameof(command))
    };

    private string[] Ask(string command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string response;
        var sent = DateTimeOffset.UtcNow;
        try
        {
            int timeout = command == "0100" ? 15000 : command[0] is '0' or '2' ? 2000 : 3000;
            response = Transfer(Frame(command), timeout, token);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidOperationException or UnauthorizedAccessException)
        {
            Traffic?.Invoke(new(sent,DateTimeOffset.UtcNow,command,e.Message,true));
            Exchange?.Invoke(command, $"Failed · {e.Message}");
            throw;
        }
        Traffic?.Invoke(new(sent,DateTimeOffset.UtcNow,command,response,false));
        var lines = response.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line != command).ToArray();
        Exchange?.Invoke(command, string.Join(" · ", lines));
        if (lines.Contains("STOPPED"))
            throw new IOException("Adapter interrupted the request. Discarded the response.");
        return lines;
    }

    private string[] Identify(string command, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return Ask(command, token); }
            catch (TimeoutException) when (attempt < 2) { }
        }
    }

    public Connection Connect(CancellationToken token)
    {
        Progress?.Invoke(Stage.Identifying);
        var device = Identify("STDI", token);
        if (device.Length != 1 || !Regex.IsMatch(device[0], @"^OBDLink EX r[0-9]+(\.[0-9]+){2}$"))
            throw new IOException("Expected an OBDLink EX. Check the selected port.");
        var chip = Identify("STI", token);
        if (chip.Length != 1 || !Regex.IsMatch(chip[0], @"^STN223[012]\s+v[0-9]+(\.[0-9]+){2}$"))
            throw new IOException("Unrecognized EX firmware. Check the adapter.");
        Progress?.Invoke(Stage.AdapterConnected);
        if (Ask("ATWS", token) is not [var banner] || !banner.StartsWith("ELM327", StringComparison.Ordinal))
            throw new IOException("Adapter restart failed.");
        foreach (var setting in new[] { "ATE0", "ATL0", "ATS1", "ATH1", "ATCAF1", "ATM0", "ATSP0" })
            if (Ask(setting, token) is not ["OK"])
                throw new IOException($"Adapter rejected {setting}. Setup stopped.");

        Progress?.Invoke(Stage.WaitingForVehicle);
        var lines = Ask("0100", token);
        if (lines is ["NO DATA" or "UNABLE TO CONNECT"] or ["SEARCHING...", "NO DATA" or "UNABLE TO CONNECT"])
            lines = Ask("0100", token);
        var modules = new Dictionary<string, uint>();
        var invalid = new List<string>();
        foreach (var (module, data) in CanFrames.Decode(lines, 1))
        {
            if (data is [0x41, 0, _, _, _, _]) modules[module] = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(2));
            else invalid.Add(module);
        }
        if (modules.Count == 0)
            throw new IOException("No valid CAN response. Check the ignition and cable, then retry.");
        Progress?.Invoke(invalid.Count > 0 ? Stage.PartialResponse : Stage.CheckComplete);
        return new(device[0], chip[0], modules, invalid.ToArray());
    }
}
