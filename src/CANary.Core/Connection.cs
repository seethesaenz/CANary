namespace CANary.Core;

public enum Stage { Identifying, AdapterConnected, WaitingForVehicle, CheckComplete, PartialResponse, Scanning }

public record Connection(string Adapter, string Firmware, Dictionary<string, uint> Support, string[] InvalidSources)
{
    public bool HasInvalidReplies => InvalidSources.Length > 0;
    public string[] Responders => Support.Keys.ToArray();
}
