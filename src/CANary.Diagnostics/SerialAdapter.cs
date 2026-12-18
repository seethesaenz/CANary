using System.Diagnostics;
using System.IO.Ports;
using System.Text;

namespace CANary.Diagnostics;

public sealed class SerialAdapter(string portName) : Adapter
{
    private readonly SerialPort port = new(portName, 115200) { WriteTimeout = 1000, ReadTimeout = 100 };

    public static string[] AvailablePorts() => SerialPort.GetPortNames().Order().ToArray();

    public static string Frame(string command) => command switch
    {
        "STDI" or "STI" or "ATWS" or "ATE0" or "ATL0" or "ATS1" or "ATH1" or
        "ATCAF1" or "ATM0" or "ATSP0" or "0100" => command + "\r",
        _ => throw new ArgumentException("Command outside the read-only allowlist.", nameof(command))
    };

    protected override string Transfer(string command, int timeoutMs, CancellationToken token)
    {
        if (!port.IsOpen)
        {
            port.Open();
            port.DiscardInBuffer();
        }
        token.ThrowIfCancellationRequested();
        port.Write(Frame(command));
        var response = new StringBuilder();
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            token.ThrowIfCancellationRequested();
            int b;
            try { b = port.ReadByte(); }
            catch (TimeoutException) { continue; }
            if (b == '>') return response.ToString();
            if (b is < 0 or > 127 || response.Length >= 4096)
                throw new IOException("Invalid adapter response. Reconnect the EX.");
            response.Append((char)b);
        }
        throw new TimeoutException($"No prompt after {command}. Check the adapter and reconnect.");
    }

    public override void Dispose() => port.Dispose();
}
