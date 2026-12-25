using CANary.Core;
using System.Text;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    private static string[] Addressing(FordModule target) =>
        ["ATSH"+target.Request, "ATCRA"+target.Response, "ATFCSH"+target.Request, "ATFCSD300000", "ATFCSM1"];
    private static readonly HashSet<string> FordSetup = FordModule.Targets
        .SelectMany(Addressing)
        .Concat(["STPR", "ATDPN", "ATFCSM0", "ATCRA", "ATSH7DF", FordModule.SoftwareNumber])
        .ToHashSet(StringComparer.Ordinal);

    private bool ConfirmFordProtocol(CancellationToken token) => Ask("STPR",token) switch
    {
        ["33"] => true,
        ["A6 [AT]"] => Ask("ATDPN",token) is ["A6"],
        _ => false
    };

    private void DiscoverFord(HashSet<string> responders, Action<ScanRow> add, CancellationToken token)
    {
        if (!ConfirmFordProtocol(token))
        {
            add(new("EX",FordModule.Section,"Ford discovery","Protocol check failed. Expected STPR 33, or A6 [AT] with ATDPN A6. Discovery skipped.",ReadingState.Invalid));
            return;
        }

        bool Configure(string command) => Ask(command,token) is ["OK"];
        foreach (var target in FordModule.Targets)
        {
            bool observed = responders.Contains(target.Response);
            if (target.Request == "7E1" && !observed) continue;
            try
            {
                if (!Addressing(target).All(Configure))
                {
                    add(new(target.Response,FordModule.Section,"Software ID","Adapter rejected addressing. Discovery stopped.",ReadingState.Invalid));
                    break;
                }
                var reply = Ask(FordModule.SoftwareNumber,token);
                add(Identity(target,reply,observed));
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                add(new(target.Response,FordModule.Section,"Software ID · F188",e.Message,ReadingState.NoData));
                throw;
            }
        }

        // Only restore after a prompt. On timeout or cancellation Scan stops and the next Connect resets the EX.
        if (!Configure("ATFCSM0") || !Configure("ATCRA") || !Configure("ATSH7DF") || !ConfirmFordProtocol(token))
            throw new IOException("Standard CAN addressing could not be restored. Reconnect before continuing.");
    }

    private static ScanRow Identity(FordModule target, string[] lines, bool observed)
    {
        ScanRow Result(string value, ReadingState state) =>
            new(target.Response,FordModule.Section,"Software ID · F188",value,state);
        if (lines is ["NO DATA"])
            return target.Optional && !observed ? Result("Not detected",ReadingState.NotDetected)
                : Result("No response",ReadingState.NoData);

        var replies = CanFrames.Decode(lines,0x22,target.Response);
        if (replies.Count != 1 || !replies.TryGetValue(target.Response,out var data) || data == null)
            return Result("Unexpected source or invalid frame",ReadingState.Invalid);
        if (data is [0x7F,0x22,0x11 or 0x12 or 0x31])
            return Result("Software ID unsupported",ReadingState.Unsupported);
        if (data is not [0x62,0xF1,0x88,_,..])
            return Result("Unexpected reply · "+Convert.ToHexString(data),ReadingState.Invalid);

        var payload = data.AsSpan(3);
        if (payload.ContainsAnyExceptInRange((byte)32,(byte)126))
            return Result(Convert.ToHexString(payload),ReadingState.Undecoded);
        string id = Encoding.ASCII.GetString(payload);
        return string.IsNullOrWhiteSpace(id) ? Result("Empty identifier",ReadingState.Invalid) : Result(id,ReadingState.Valid);
    }
}
