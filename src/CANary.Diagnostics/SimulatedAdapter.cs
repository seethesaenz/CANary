namespace CANary.Diagnostics;

public enum Scenario { Healthy, Partial, WrongAdapter, NoResponse, BadFrame, Unplugged, Slow }

public sealed class SimulatedAdapter(Scenario scenario) : Adapter
{
    private readonly List<string> commands = [];
    public IReadOnlyList<string> Commands => commands;

    protected override string Transfer(string frame, int timeoutMs, CancellationToken token)
    {
        string command = frame.TrimEnd('\r');
        commands.Add(command);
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
            "0100" when scenario == Scenario.Unplugged => throw new IOException("USB disconnected during discovery."),
            "0100" when scenario == Scenario.BadFrame => "7E8 06 41 00 BE\r",
            "0100" when scenario == Scenario.NoResponse => "NO DATA\r",
            "0100" when scenario == Scenario.Partial => "7E8 06 41 00 BE 3E B8 13\r7E9 06 41\r",
            "0100" => "SEARCHING...\r7E8 06 41 00 BE 3E B8 13\r7E9 06 41 00 80 00 00 01\r",
            _ => "OK\r"
        };
    }

    public override void Dispose() { }
}
