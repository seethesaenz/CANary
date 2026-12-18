using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using CANary.Diagnostics;

namespace CANary.App;

internal sealed record ExPort(string Name, string Id, bool Recognized, bool LastUsed)
{
    private const string Preferences = @"HKEY_CURRENT_USER\Software\CANary";
    public override string ToString() => Name + (LastUsed ? " · Last used" : Recognized ? " · EX" : " · FTDI");

    public static List<ExPort> Discover()
    {
        var ports = new List<ExPort>();
        try
        {
            var lastId = Registry.GetValue(Preferences, "LastAdapter", null) as string;
            var present = SerialAdapter.AvailablePorts();
            using var active = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\FTSER2K\Enum");
            if (active == null) return ports;
            foreach (var key in active.GetValueNames())
            {
                if (active.GetValue(key) is not string instance ||
                    !instance.StartsWith(@"FTDIBUS\", StringComparison.OrdinalIgnoreCase)) continue;
                using var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance);
                using var settings = device?.OpenSubKey("Device Parameters");
                if (settings?.GetValue("PortName") is not string name || !present.Contains(name)) continue;
                var label = device?.GetValue("FriendlyName") as string;
                var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance)));
                var known = label?.Contains("OBDLink EX", StringComparison.OrdinalIgnoreCase) == true;
                ports.Add(new(name, id, known || lastId == id, lastId == id));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
        return ports;
    }

    public void Remember()
    {
        try { Registry.SetValue(Preferences, "LastAdapter", Id); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // A restricted Windows account can still use manual selection.
        }
    }
}
