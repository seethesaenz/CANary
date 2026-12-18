using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CANary.Core;
using CANary.Diagnostics;

namespace CANary.App;

public sealed class ConnectionViewModel : INotifyPropertyChanged
{
    private object? selection;
    private bool hardware;
    private CancellationTokenSource? pending;
    private Adapter? connected;

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<string> Exchanges { get; } = [];
    public bool Idle => pending == null && connected == null;
    public bool CanAct => selection != null && pending?.IsCancellationRequested != true;
    public string ActionLabel => Idle ? "Connect" : pending != null ? "Cancel" : "Disconnect";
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

    public void Select(bool usb, object? option)
    {
        hardware = usb;
        selection = option;
        Exchanges.Clear();
        Device = Responders = "Not checked";
        Show("Ready to connect", usb ? "Choose the EX port. If missing, check the USB cable and FTDI driver."
            : "Choose a scenario and connect to try the read-only handshake.");
    }

    public async Task ConnectAsync()
    {
        if (!Idle || selection == null) return;
        Select(hardware, selection);
        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        Adapter adapter = selection is Scenario scenario
            ? new SimulatedAdapter(scenario) : new SerialAdapter((string)selection);
        var progress = new Progress<Action>(action =>
        {
            if (pending == cancellation && !cancellation.IsCancellationRequested) action();
        });
        void Post(Action action) => ((IProgress<Action>)progress).Report(action);
        adapter.Exchange += (command, response) => Post(() => Exchanges.Add($"{command,-7} {response}"));
        adapter.Progress += stage => Post(() =>
        {
            if (stage == Stage.AdapterConnected) Show("Adapter connected", "Configuring the EX.");
            if (stage == Stage.WaitingForVehicle) Show("Waiting for vehicle", "Checking for a supported CAN reply.");
        });
        Show("Identifying adapter", "Checking EX identity and firmware.");
        try
        {
            var result = await Task.Run(() => adapter.Connect(cancellation.Token));
            cancellation.Token.ThrowIfCancellationRequested();
            connected = adapter;
            Device = result.Adapter + "  ·  " + result.Firmware;
            Responders = string.Join("   /   ", result.Responders);
            Show(result.Partial ? "Partial response" : "Connected",
                result.Partial ? "At least one reply was incomplete. Coverage is unknown."
                    : "Supported parameters received. This connection check does not read fault codes.",
                result.Partial ? "#FFC170" : "#57E5BC");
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
            if (connected == null) adapter.Dispose();
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public void Disconnect()
    {
        if (pending != null)
        {
            pending.Cancel();
            Show("Disconnecting", "Stopping the connection check.");
            return;
        }
        connected?.Dispose();
        connected = null;
        Show("Disconnected", "Last check shown. Connect to refresh.");
    }
}
