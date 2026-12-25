namespace CANary.Diagnostics;

public enum Scenario { Healthy, Misfire, Partial, Interrupted, WrongAdapter, NoResponse, BadFrame, Unplugged, Slow, Dropout, Ford }

public sealed class SimulatedAdapter(Scenario scenario) : Adapter
{
    private readonly List<string> commands = [];
    private readonly Dictionary<string, int> counts = [];
    private string header = "7DF";
    public IReadOnlyList<string> Commands => commands;

    protected override string Transfer(string frame, int timeoutMs, CancellationToken token)
    {
        string command = frame.TrimEnd('\r');
        if (commands.Count == 512) commands.RemoveRange(0, 256);
        commands.Add(command);
        if (command.StartsWith("ATSH",StringComparison.Ordinal)) header = command[4..];
        int tick = counts.GetValueOrDefault(command);
        counts[command] = tick + 1;
        int rpm = (int)(1480 + 470 * Math.Sin(tick / 12.0) + 100 * Math.Sin(tick / 3.0));
        if (scenario == Scenario.Slow && command == "0100")
        {
            token.WaitHandle.WaitOne(2500);
            token.ThrowIfCancellationRequested();
        }
        return command switch
        {
            "STDI" when scenario == Scenario.WrongAdapter => "?\r",
            "STDI" => "STDI\rOBDLink EX r2.7.1\r",
            "STI" => "STI\rSTN2230 v5.6.0\r",
            "ATWS" => "ELM327 v1.4b\r",
            "STPR" => "33",
            "0902" when scenario == Scenario.Ford =>
                "7E8 10 14 49 02 01 31 46 54\r7E8 21 45 57 31 45 50 31 46\r7E8 22 46 41 30 30 30 30 30",
            CANary.Core.FordModule.SoftwareNumber when scenario == Scenario.Ford => header switch
            {
                "7E0" => "7E8 06 62 F1 88 01 AB 00",
                "7E1" => "7E9 06 62 F1 88 54 43 4D",
                "726" => "72E 10 0D 62 F1 88 53 49 4D\r72E 21 2D 42 43 4D 2D 30 31",
                "7D0" => "7D8 03 7F 22 31",
                _ => "NO DATA"
            },
            "0100" when scenario == Scenario.Unplugged => throw new IOException("USB disconnected during discovery."),
            "0100" when scenario == Scenario.BadFrame => "7E8 06 41 00 BE\r",
            "0100" when scenario == Scenario.NoResponse => "NO DATA\r",
            "0100" when scenario == Scenario.Partial => "7E8 06 41 00 98 18 00 01\r7E9 06 41\r",
            "0100" => "SEARCHING...\r7E8 06 41 00 98 18 00 01\r7E9 06 41 00 00 00 00 00\r",
            "0101" when scenario == Scenario.Misfire => "7E8 06 41 01 81 07 65 01",
            "0101" => "7E8 06 41 01 00 07 65 00",
            "0104" => tick == 0 ? "7E8 03 41 04 35" : $"7E8 03 41 04 {(int)(85 + 35 * Math.Sin(tick / 6.0)):X2}",
            "0105" => $"7E8 03 41 05 {130 + tick / 4 % 4:X2}",
            "010C" when scenario == Scenario.Dropout && tick % 40 is >= 20 and <= 22 => "NO DATA",
            "010C" => tick == 0 ? "7E8 04 41 0C 0B B8" : $"7E8 04 41 0C {rpm * 4:X4}",
            "010D" => tick == 0 ? "7E8 03 41 0D 00" : $"7E8 03 41 0D {(int)(45 + 17 * Math.Sin(tick / 12.0)):X2}",
            "0120" => "7E8 06 41 20 00 02 00 00",
            "012F" => "7E8 03 41 2F 80",
            "020200" when scenario == Scenario.Misfire => "7E8 05 42 02 00 03 02\r7E9 05 42 02 00 00 00",
            "020200" => "7E8 05 42 02 00 00 00\r7E9 05 42 02 00 00 00",
            "020000" => "7E8 07 42 00 00 58 18 00 00",
            "020400" => "7E8 04 42 04 00 6B",
            "020500" => "7E8 04 42 05 00 82",
            "020C00" => "7E8 05 42 0C 00 1C C8",
            "020D00" => "7E8 04 42 0D 00 3A",
            "0900" => "7E8 06 49 00 40 00 00 00\r7E9 06 49 00 00 00 00 00",
            "0902" => "7E8 10 14 49 02 01 31 54 45\r7E8 21 53 54 31 32 33 34 35\r7E8 22 36 37 38 39 30 31 32",
            "0600" => "7E8 06 46 00 80 00 00 00\r7E9 06 46 00 00 00 00 00",
            "0601" => "7E8 10 0A 46 01 81 FF 00 20\r7E8 21 00 00 00 FF",
            "03" when scenario is Scenario.Misfire or Scenario.Interrupted => "7E8 04 43 01 03 02\r7E9 02 43 00",
            "07" when scenario == Scenario.Interrupted => throw new IOException("USB disconnected during scan."),
            "07" when scenario == Scenario.Misfire => "7E8 04 47 01 03 02\r7E9 02 47 00",
            "0A" when scenario == Scenario.Misfire => "7E8 02 4A 00\r7E9 04 4A 01 07 00",
            "03" or "07" or "0A" => $"7E8 02 4{command[1]} 00\r7E9 02 4{command[1]} 00",
            _ => "OK\r"
        };
    }

    public override void Dispose() { }
}
