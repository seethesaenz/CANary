namespace CANary.Core;

public enum Stage { Identifying, AdapterConnected, WaitingForVehicle, CheckComplete, PartialResponse }

public record Connection(string Adapter, string Firmware, string[] Responders, bool HasInvalidReplies);
