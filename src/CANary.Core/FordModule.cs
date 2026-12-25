namespace CANary.Core;

public sealed record FordModule(string Request, string Response, string System, string Label, bool Optional = false)
{
    public const string Section = "Ford enhanced";
    public const string SoftwareNumber = "22F188";
    // Fixed diagnostic routes only. A module address is not evidence of a compatible calibration.
    public static IReadOnlyList<FordModule> Targets { get; } = Array.AsReadOnly<FordModule>(
    [
        new("7E0", "7E8", "Powertrain", "Engine · PCM"),
        new("7E1", "7E9", "Powertrain", "Transmission candidate · TCM", true),
        new("726", "72E", "Body", "Body control · BCM"),
        new("736", "73E", "Parking", "Parking aid · PAM", true),
        new("7D0", "7D8", "Infotainment", "Connectivity · APIM", true)
    ]);
}
