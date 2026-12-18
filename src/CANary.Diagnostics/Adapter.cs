using System.Text.RegularExpressions;
using CANary.Core;

namespace CANary.Diagnostics;

public abstract class Adapter : IDisposable
{
    public event Action<Stage>? Progress;
    public event Action<string, string>? Exchange;

    protected abstract string Transfer(string command, int timeoutMs, CancellationToken token);
    public abstract void Dispose();

    private string[] Ask(string command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var response = Transfer(command, command == "0100" ? 15000 : 3000, token);
        var lines = response.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line != command).ToArray();
        Exchange?.Invoke(command, string.Join(" · ", lines));
        return lines;
    }

    public Connection Connect(CancellationToken token)
    {
        Progress?.Invoke(Stage.Identifying);
        var device = Ask("STDI", token);
        if (device.Length != 1 || !Regex.IsMatch(device[0], @"^OBDLink EX r[0-9.]+$"))
            throw new IOException("Expected an OBDLink EX. Check the selected port.");
        var chip = Ask("STI", token);
        if (chip.Length != 1 || !Regex.IsMatch(chip[0], @"^STN223[012]\s+v?[0-9.]+$"))
            throw new IOException("Unrecognized EX firmware. Check the adapter.");
        Progress?.Invoke(Stage.AdapterConnected);
        if (Ask("ATWS", token) is not [var banner] || !banner.StartsWith("ELM327", StringComparison.Ordinal))
            throw new IOException("Adapter restart failed.");
        foreach (var setting in new[] { "ATE0", "ATL0", "ATS1", "ATH1", "ATCAF1", "ATM0", "ATSP0" })
            if (Ask(setting, token) is not ["OK"])
                throw new IOException($"Adapter rejected {setting}. Setup stopped.");

        Progress?.Invoke(Stage.WaitingForVehicle);
        var lines = Ask("0100", token);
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
        Progress?.Invoke(partial ? Stage.Partial : Stage.Connected);
        return new(device[0], chip[0], modules.ToArray(), partial);
    }
}
