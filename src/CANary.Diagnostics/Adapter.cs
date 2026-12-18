using System.Text.RegularExpressions;
using CANary.Core;

namespace CANary.Diagnostics;

public abstract class Adapter : IDisposable
{
    public event Action<Stage>? Progress;
    public event Action<string, string>? Exchange;

    protected abstract string Transfer(string frame, int timeoutMs, CancellationToken token);
    public abstract void Dispose();

    public static string Frame(string command) => command switch
    {
        "STDI" or "STI" or "ATWS" or "ATE0" or "ATL0" or "ATS1" or "ATH1" or
        "ATCAF1" or "ATM0" or "ATSP0" or "0100" => command + "\r",
        _ => throw new ArgumentException("Command outside the read-only allowlist.", nameof(command))
    };

    private string[] Ask(string command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var response = Transfer(Frame(command), command == "0100" ? 15000 : 3000, token);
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
        var modules = new HashSet<string>();
        bool partial = false;
        foreach (var line in lines)
        {
            if (line == "SEARCHING...") continue;
            var match = Regex.Match(line.Replace(" ", ""), @"^(7E[89A-F]|18DAF1[0-9A-F]{2})064100[0-9A-F]{8}([0-9A-F]{2})?$");
            if (match.Success) modules.Add(match.Groups[1].Value);
            else partial = true;
        }
        if (modules.Count == 0)
            throw new IOException("No valid CAN response. Check the ignition and cable, then retry.");
        Progress?.Invoke(partial ? Stage.PartialResponse : Stage.CheckComplete);
        return new(device[0], chip[0], modules.ToArray(), partial);
    }
}
