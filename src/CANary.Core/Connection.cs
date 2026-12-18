namespace CANary.Core;

public enum Stage { Identifying, AdapterConnected, WaitingForVehicle, Connected, Partial }

public record Connection(string Adapter, string Firmware, string[] Responders, bool Partial);
