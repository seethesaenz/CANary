using System.Diagnostics;
using System.IO.Ports;
using System.Text;

namespace CANary.Diagnostics;

public sealed class SerialAdapter(string portName) : Adapter
{
    private readonly SerialPort port = new(portName, 115200) { WriteTimeout = 1000, ReadTimeout = 100 };

    public static string[] AvailablePorts() => SerialPort.GetPortNames().Order().ToArray();

    protected override string Transfer(string frame, int timeoutMs, CancellationToken token)
    {
        if (!port.IsOpen)
        {
            port.Open();
            port.DiscardInBuffer();
        }
        token.ThrowIfCancellationRequested();
        port.Write(frame);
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
        port.Close();
        throw new TimeoutException("No prompt from adapter. Check the USB cable and retry.");
    }

    public override void Dispose() => port.Dispose();
}
