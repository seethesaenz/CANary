using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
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
    public bool Idle => pending == null;
    public bool CanAct => selection != null && pending?.IsCancellationRequested != true;
    public string ActionLabel => Idle ? "Connect" : "Cancel";
    public string SourceLabel => hardware ? "USB    /    115200 BAUD" : "SIMULATOR    /    SYNTHETIC DATA";
    public string Heading => hardware ? "OBDLink EX" : "2015 Ford F-150";
    public string Subtitle => hardware
        ? "Select only the EX port. Connect checks the adapter and requests supported parameters over CAN."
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
        Device = Responders = "Not checked";
        Show("Ready to connect", hardware ? "Choose the EX port. If missing, check the USB cable and FTDI driver."
            : "Choose a scenario and connect to try the read-only handshake.");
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
                    if (stage == Stage.WaitingForVehicle) Show("Waiting for vehicle", "Checking for a supported CAN reply.");
                });
                return adapter.Connect(cancellation.Token);
            });
            cancellation.Token.ThrowIfCancellationRequested();
            if (selection is ExPort port) port.Remember();
            Device = result.Adapter + "  ·  " + result.Firmware;
            Responders = string.Join("   /   ", result.Responders);
            Show(result.HasInvalidReplies ? "Partial response" : "Check complete",
                result.HasInvalidReplies ? "Unrecognized or incomplete response. Coverage is unknown."
                    : "Supported parameters received. Connection closed after this read-only check.",
                result.HasInvalidReplies ? "#FFC170" : "#57E5BC");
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
