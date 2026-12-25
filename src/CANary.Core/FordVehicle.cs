namespace CANary.Core;

public sealed record FordVehicle(string Description, bool ReferenceTruck)
{
    public static FordVehicle? Identify(IEnumerable<ScanRow> rows)
    {
        var vins = rows.Where(r => r.Section == "Vehicle" && r.Name == "VIN" && r.State == ReadingState.Valid)
            .Select(r => r.Value).Distinct().ToArray();
        if (vins is not [var vin] || !Valid(vin) || vin[..3] is not ("1FT" or "1FA" or "1FM" or "2FT" or "3FT"))
            return null;
        if (vin[..3] != "1FT" || vin[9] != 'F' || vin[6] is not ('E' or 'C')
            || vin[4] is not ('W' or 'F' or 'X') || vin[5] != '1')
            return new("Ford · Standard coverage", false);

        bool fourWheel = vin[6] == 'E';
        bool ecoBoost = vin[7] == 'P';
        string drive = fourWheel ? "4WD" : "2WD";
        return new($"2015 Ford F-150 · {drive}" + (ecoBoost ? " · 2.7L EcoBoost" : ""), fourWheel && ecoBoost);
    }

    private static bool Valid(string vin)
    {
        if (vin.Length != 17) return false;
        // 49 CFR 565.15, tables III and IV. Position nine carries the check digit.
        const string alphabet = "0123456789ABCDEFGHJKLMNPRSTUVWXYZ";
        const string values =   "012345678912345678123457923456789";
        ReadOnlySpan<int> weights = [8,7,6,5,4,3,2,10,0,9,8,7,6,5,4,3,2];
        int sum = 0;
        for (int i = 0; i < vin.Length; i++)
        {
            int n = alphabet.IndexOf(vin[i]);
            if (n < 0) return false;
            sum += (values[n]-'0') * weights[i];
        }
        return vin[8] == "0123456789X"[sum % 11];
    }
}
