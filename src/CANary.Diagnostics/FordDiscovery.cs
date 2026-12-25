using CANary.Core;
using System.Text;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    private const string SoftwareNumber = "22F188";
    private static readonly HashSet<string> FordSetup = FordModule.Targets
        .SelectMany(m => new[] { "ATSH"+m.Request, "ATCRA"+m.Response, "ATFCSH"+m.Request })
        .Concat(["STPR", "ATFCSD300000", "ATFCSM1", "ATFCSM0", "ATCRA", "ATSH7DF", SoftwareNumber])
        .ToHashSet(StringComparer.Ordinal);

    private void DiscoverFord(Connection connection, Action<ScanRow> add, CancellationToken token)
    {
        if (Ask("STPR",token) is not ["33"])
        {
            add(new("EX","Coverage","Ford discovery","11-bit 500 kbit/s CAN not confirmed. No enhanced requests sent.",ReadingState.Invalid));
            return;
        }

        bool Configure(string command) => Ask(command,token) is ["OK"];
        foreach (var target in FordModule.Targets)
        {
            bool observed = connection.Support.ContainsKey(target.Response);
            if (target.Request == "7E1" && !observed) continue;
            if (!Configure("ATSH"+target.Request) || !Configure("ATCRA"+target.Response)
                || !Configure("ATFCSH"+target.Request) || !Configure("ATFCSD300000") || !Configure("ATFCSM1"))
            {
                add(new(target.Response,"Ford enhanced","Software ID","Adapter rejected addressing. Discovery stopped.",ReadingState.Invalid));
                break;
            }
            try { add(Identity(target,Ask(SoftwareNumber,token),observed)); }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                add(new(target.Response,"Ford enhanced","Software ID · F188",e.Message,ReadingState.NoData));
                throw;
            }
        }

        // Only restore after a prompt. On timeout or cancellation Scan stops and the next Connect resets the EX.
        if (!Configure("ATFCSM0") || !Configure("ATCRA") || !Configure("ATSH7DF") || Ask("STPR",token) is not ["33"])
            throw new IOException("Standard CAN addressing could not be restored. Reconnect before continuing.");
    }

    private static ScanRow Identity(FordModule target, string[] lines, bool observed)
    {
        ScanRow Result(string value, ReadingState state) =>
            new(target.Response,"Ford enhanced","Software ID · F188",value,state);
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
        if (payload.Length > 64 || payload.ContainsAnyExceptInRange((byte)32,(byte)126))
            return Result(Convert.ToHexString(payload),ReadingState.Undecoded);
        string id = Encoding.ASCII.GetString(payload).Trim();
        return id.Length == 0 ? Result("Empty identifier",ReadingState.Invalid) : Result(id,ReadingState.Valid);
    }
}
