namespace CANary.Core;

public record DisplayUnit(string Label, double Scale = 1, double Offset = 0)
{
    public double Convert(double value) => value * Scale + Offset;

    public static DisplayUnit For(string unit, bool us) => (unit, us) switch
    {
        ("°C", true) => new("°F", 1.8, 32),
        ("km/h", true) => new("mph", 1 / 1.609344),
        ("kPa", true) => new("psi", 1 / 6.894757293),
        ("g/s", true) => new("lb/min", 60 / 453.59237),
        _ => new(unit)
    };
}
