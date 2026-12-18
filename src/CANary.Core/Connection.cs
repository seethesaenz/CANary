namespace CANary.Core;

public enum Stage { Identifying, AdapterConnected, WaitingForVehicle, CheckComplete, PartialResponse, Scanning }

public record Connection(string Adapter, string Firmware, Dictionary<string, uint> Support, bool HasInvalidReplies)
{
    public string[] Responders => Support.Keys.ToArray();
}
