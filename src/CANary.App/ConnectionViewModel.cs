using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CANary.Core;
using CANary.Diagnostics;

namespace CANary.App;

public sealed class ConnectionViewModel : INotifyPropertyChanged
{
    private object? selection;
    private bool hardware => selection is not Scenario;
    private CancellationTokenSource? pending;

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<string> Exchanges { get; } = [];
    private readonly ObservableCollection<ScanRow> rows = [];
    public ListCollectionView Results { get; }
    public string Summary { get; private set; } = "Not scanned";
    public string Guidance { get; private set; } = "";

    public ConnectionViewModel()
    {
        Results = new ListCollectionView(rows);
        View("Fault codes");
    }

    public void View(string section)
    {
        Results.Filter = item =>
        {
            var row = (ScanRow)item;
            return section switch
            {
                "Freeze frame" => row.Section.StartsWith(section, StringComparison.Ordinal),
                "Coverage" => row.State != ReadingState.Valid,
                _ => row.Section == section
            };
        };
        Guidance = section switch
        {
            "Coverage" => "Missing, invalid, unsupported and undecoded readings",
            "Freeze frame" => "Frame 0 by module and triggering code",
            "Snapshot" => "Single readings at scan time · Metric units",
            "Monitors" => "Stored tests · Raw values and limits are hexadecimal",
            "Vehicle" => "Vehicle identifiers · Keep these details private",
            _ => "Standard OBD-II · Results by source and status"
        };
        PropertyChanged?.Invoke(this, new(null));
    }

    public bool Idle => pending == null;
    public bool CanAct => selection != null && pending?.IsCancellationRequested != true;
    public string ActionLabel => Idle ? "Scan" : "Cancel";
    public string SourceLabel => hardware ? "USB    /    115200 BAUD" : "SIMULATOR    /    SYNTHETIC DATA";
    public string Heading => hardware ? "OBDLink EX" : "2015 Ford F-150";
    public string Subtitle => hardware
        ? "Select the EX port to read standard codes, freeze frames and vehicle data over CAN."
        : "XLT 4WD   ·   2.7L EcoBoost   ·   Simulation runs without opening a serial port.";
    public string Status { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public string Accent { get; private set; } = "";
    public string Device { get; private set; } = "";
    public string Responders { get; private set; } = "";

    private void Show(string status, string detail, string color = "#FFDB39")
    {
        Status = status;
        Detail = detail;
        Accent = color;
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Select(object? option)
    {
        if (!Idle) return;
        selection = option;
        Exchanges.Clear();
        rows.Clear();
        Summary = "Not scanned";
        Device = Responders = "Not checked";
        Show("Ready to connect", hardware ? "Choose the EX port. If missing, check the USB cable and FTDI driver."
            : "Choose a scenario and scan. Try Misfire to inspect a saved freeze frame.");
    }

    public async Task ConnectAsync()
    {
        if (!Idle || selection == null) return;
        Select(selection);
        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        IProgress<Action> progress = new Progress<Action>(action =>
        {
            if (pending == cancellation && !cancellation.IsCancellationRequested) action();
        });
        Show("Identifying adapter", "Checking EX identity and firmware.");
        try
        {
            var result = await Task.Run(() =>
            {
                using Adapter adapter = selection switch
                {
                    Scenario scenario => new SimulatedAdapter(scenario),
                    ExPort port when ExPort.Discover().Any(p => p.Id == port.Id && p.Name == port.Name)
                        => new SerialAdapter(port.Name),
                    _ => throw new IOException("Port changed. Refresh the device list.")
                };
                adapter.Exchange += (command, response) => progress.Report(() => Exchanges.Add($"{command,-7} {response}"));
                adapter.Progress += stage => progress.Report(() =>
                {
                    if (stage == Stage.AdapterConnected) Show("Adapter connected", "Configuring the EX.");
                    if (stage == Stage.Scanning) Show("Scanning", "Reading codes, saved conditions and supported parameters…");
                    if (stage == Stage.WaitingForVehicle) Show("Waiting for vehicle", "Checking for a supported CAN reply.");
                });
                adapter.Reading += row => progress.Report(() => rows.Add(row));
                return adapter.Scan(cancellation.Token);
            });
            if (selection is ExPort port && !cancellation.IsCancellationRequested) port.Remember();
            Device = result.Connection.Adapter + "  ·  " + result.Connection.Firmware;
            Responders = string.Join("   /   ", result.Connection.Responders);
            if (rows.Count != result.Rows.Count)
            {
                rows.Clear();
                foreach (var row in result.Rows) rows.Add(row);
            }
            int count = rows.Count(r => r.Section == "Fault codes" && r.State == ReadingState.Valid && r.Value != "No codes");
            Summary = $"{count} code records received";
            var interruption = rows.FirstOrDefault(r => r.Name == "Scan interrupted");
            if (result.Partial)
                Show("Partial scan", interruption?.Value ?? "Some expected replies failed. Check Coverage before interpreting the results.", "#FFC170");
            else
                Show("Standard scan complete", $"{Summary}. See Coverage for unsupported or undecoded readings.",
                    count == 0 ? "#57E5BC" : "#FFC170");
        }
        catch (OperationCanceledException)
        {
            Show("Disconnected", "Connection cancelled.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                   or InvalidOperationException or ArgumentException)
        {
            Show("Connection failed", ex is UnauthorizedAccessException
                ? "Port unavailable. Close other scan tools and retry." : ex.Message, "#FFC170");
        }
        finally
        {
            pending = null;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public void Disconnect()
    {
        if (pending != null)
        {
            pending.Cancel();
            Show("Disconnecting", "Stopping the connection check.");
        }
    }
}
