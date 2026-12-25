using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using CANary.Storage;
using CANary.Core;
using CANary.Diagnostics;

namespace CANary.App;

public sealed class ConnectionViewModel : INotifyPropertyChanged
{
    private object? selection;
    private Vehicle? vehicle;
    private Recorder? recorder;
    private bool gap;
    private long lastGood, outageMs;
    public long OutageMilliseconds => outageMs + (gap ? Math.Max(0,Elapsed.ElapsedMilliseconds-lastGood) : 0);
    public string SaveStatus { get; private set; } = "";
    public string RecordLabel => recorder?.Active == true ? "Stop recording" : "Record";
    public bool CanRecord => recorder != null && CanAct;
    public Func<List<Vehicle>,Vehicle?>? ChooseVehicle { get; set; }

    private void Save(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException
            or System.Text.Json.JsonException or InvalidDataException)
        {
            recorder?.Abandon();
            recorder = null;
            SaveStatus = "Saving stopped · " + ex.Message;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    private void SaveScan(ScanResult result, DateTimeOffset started, List<Entry> traffic)
    {
        long duration = (long)(DateTimeOffset.UtcNow-started).TotalMilliseconds;
        var db = history;
        var vins = result.Vins.Select(v=>v.Value).Distinct().ToArray();
        string? key = !hardware ? "simulator" : vins.Length == 1 ? "vin:" + vins[0] : null;
        var profiles = db.List().Select(s=>s.Vehicle).DistinctBy(v=>v.Key).ToList();
        vehicle = key == null ? ChooseVehicle?.Invoke(profiles.Where(v=>v.Key!="simulator").ToList())
            : profiles.Find(v=>v.Key==key) ?? new Vehicle(key, hardware ? "VIN ending " + vins[0][^6..] : "Simulator");
        if (vehicle == null) { SaveStatus = "No vehicle selected · scan in memory only"; return; }
        db.Save(new(new(vehicle,"Scan",started,duration,result.Partial),traffic,result));
        SaveStatus = $"Saved · {vehicle.Name}    {db.Usage()}";
    }

    public event Action<long>? RecordingFinished;
    private void StopRecording(long now,bool interrupted)
    {
        if (recorder?.SessionId is not long id) return;
        recorder.Stop(now,interrupted);
        RecordingFinished?.Invoke(id);
    }

    public void Record(bool marker)
    {
        if (!CanRecord || recorder == null) return;
        Save(() =>
        {
            long now = Elapsed.ElapsedMilliseconds;
            if (marker) recorder.Mark(now);
            else if (recorder.Active) StopRecording(now,gap);
            else recorder.Start(now);
            SaveStatus = (recorder.Active ? "● Recording" : "Saved") +
                (marker ? $"   ·   Event at {now/1000d:F1} s" : "") + "   ·   " + history.Usage() +
                (recorder.PowerRequestFailed ? "   ·   Windows could not keep the system awake" : "");
            PropertyChanged?.Invoke(this,new(null));
        });
    }

    private bool hardware => selection is not Scenario;
    private CancellationTokenSource? pending;
    public ScanResult? Scan { get; private set; }
    public IReadOnlyList<Entry> Traffic { get; private set; } = [];
    public event Action<ScanResult?>? ScanChanged;
    public bool Monitoring { get; private set; }
    public Stopwatch Elapsed { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public ObservableCollection<string> Exchanges { get; } = [];
    private readonly ObservableCollection<ScanRow> rows = [];
    public ListCollectionView Results { get; }
    public string Summary { get; private set; } = "Not scanned";
    public string Guidance { get; private set; } = "";

    private readonly History history;

    public ConnectionViewModel(History? storage = null)
    {
        history = storage ?? History.Local;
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
    public string ActionLabel => Idle ? "Scan" : Monitoring ? "Stop monitoring" : "Cancel";
    public string SourceLabel => hardware ? "USB    /    115200 BAUD" : "SIMULATOR    /    SYNTHETIC DATA";
    public string Heading => Scan != null && FordVehicle.Identify(Scan.Rows) is {} ford
        ? ford.Description : hardware ? "OBDLink EX" : "2015 Ford F-150";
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
        vehicle = null;
        SaveStatus = "";
        Scan = null;
        Traffic = [];
        ScanChanged?.Invoke(null);
        Exchanges.Clear();
        rows.Clear();
        Summary = "Not scanned";
        Device = Responders = "Not checked";
        Show("Ready to connect", hardware ? "Choose the EX port. If missing, check the USB cable and FTDI driver."
            : "Choose a scenario and scan. Try Misfire to inspect a saved freeze frame.");
    }

    private Adapter OpenAdapter() => selection switch
    {
        Scenario scenario => new SimulatedAdapter(scenario),
        ExPort port when ExPort.Discover().Any(p => p.Id == port.Id && p.Name == port.Name)
            => new SerialAdapter(port.Name),
        _ => throw new IOException("Port changed. Refresh the device list.")
    };

    public async Task ConnectAsync(bool discoverFord = false)
    {
        if (!Idle || selection == null) return;
        Select(selection);
        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        IProgress<Action> progress = new Progress<Action>(action =>
        {
            if (pending == cancellation) action();
        });
        var started = DateTimeOffset.UtcNow;
        List<Entry> traffic = [];
        Show("Identifying adapter", "Checking EX identity and firmware.");
        try
        {
            var result = await Task.Run(() =>
            {
                using Adapter adapter = OpenAdapter();
                adapter.Traffic += raw => traffic.Add(new(Math.Max(0,(long)(raw.Received-started).TotalMilliseconds), Raw:raw));
                adapter.Exchange += (command, response) =>
                {
                    var entry = $"{DateTimeOffset.Now:HH:mm:ss.fff}  {command,-7} {response}";
                    progress.Report(() => Exchanges.Add(entry));
                };
                adapter.Progress += stage => progress.Report(() =>
                {
                    if (stage == Stage.AdapterConnected) Show("Adapter connected", "Configuring the EX.");
                    if (stage == Stage.Scanning) Show("Scanning", "Reading codes, saved conditions and supported parameters…");
                    if (stage == Stage.WaitingForVehicle) Show("Waiting for vehicle", "Checking for a supported CAN reply.");
                });
                adapter.Reading += row => progress.Report(() => rows.Add(row));
                return adapter.Scan(cancellation.Token, discoverFord || selection is Scenario.Ford);
            });
            if (selection is ExPort port && !cancellation.IsCancellationRequested) port.Remember();
            Scan = result;
            Traffic = traffic;
            Save(() => SaveScan(result,started,traffic));
            ScanChanged?.Invoke(result);
            Device = result.Connection.Adapter + "  ·  " + result.Connection.Firmware;
            Responders = string.Join("   /   ", result.RespondingModules());
            if (rows.Count != result.Rows.Count)
            {
                rows.Clear();
                foreach (var row in result.Rows) rows.Add(row);
            }
            int count = rows.Count(r => r.FaultCode != null);
            Summary = count > 0 ? string.Join(Environment.NewLine, result.FaultSummary())
                : result.StandardPartial ? "Unknown · incomplete scan" : "No standard code records received";
            if (result.Partial && !result.StandardPartial)
                Show("Standard scan complete · Ford discovery partial", result.Interruption ?? "Check Modules and Coverage for unanswered identification requests.", "#FFC170");
            else if (result.Partial)
                Show("Partial scan", result.Interruption ?? "Some expected replies failed. Check Coverage before interpreting the results.", "#FFC170");
            else
                Show("Standard scan complete", $"{count} code records received. See Coverage for unsupported or undecoded readings.",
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

    public async Task MonitorAsync(Dictionary<SensorId, Priority> choices, Action<long, ScanRow> receive)
    {
        if (!Idle || Scan == null || choices.Count == 0) return;
        var scan = Scan;
        using var cancel = new CancellationTokenSource();
        pending = cancel;
        Monitoring = true;
        Elapsed.Restart();
        gap = false;
        lastGood = outageMs = 0;
        var vins=scan.Vins.Select(v=>v.Value).Distinct().ToArray();
        if (vehicle != null) recorder = new Recorder(history,vehicle,RecordingPower.Acquire,vins.Length==1 ? vins[0] : null);
        Show("Connecting for live data", "Checking adapter and vehicle identity…");
        IProgress<Action> updates = new Progress<Action>(action =>
        {
            if (pending == cancel) action();
        });
        void Capture(Entry entry)
        {
            if (recorder != null) Save(() => recorder.Add(entry));
        }
        int resumes = 0;
        void PowerChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if (args.Mode == Microsoft.Win32.PowerModes.Resume) Interlocked.Increment(ref resumes);
        }
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerChanged;
        try
        {
            await Task.Run(() => Adapter.Monitor(OpenAdapter, scan, choices, row =>
            {
                long ms = Elapsed.ElapsedMilliseconds;
                updates.Report(() =>
                {
                    if (row.HasSample)
                    {
                        if (gap)
                        {
                            outageMs+=ms-lastGood;
                            Capture(new(ms,Event:"gap_end"));
                            gap=false;
                        }
                        lastGood=ms;
                    }
                    Capture(new(ms,row));
                    receive(ms,row);
                });
            }, recovering =>
            {
                long ms = Elapsed.ElapsedMilliseconds;
                updates.Report(() =>
                {
                    if (recovering && !gap) { Capture(new(ms,Event:"gap_start")); gap=true; }
                    if (recovering) Show("Reconnecting", "Checking the same adapter and VIN for up to 30 seconds…");
                    else Show("Live monitoring", $"{choices.Count} readings selected · {SourceLabel} · Last 60 seconds in memory", "#57E5BC");
                });
            }, cancel.Token, raw =>
            {
                var item = new Entry(Elapsed.ElapsedMilliseconds,Raw:raw);
                updates.Report(() => Capture(item));
            }, () => Volatile.Read(ref resumes)));
        }
        catch (OperationCanceledException)
        {
            Show("Monitoring stopped", "Graphs paused. Starting again clears the live readings.");
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException
                                   or InvalidOperationException or ArgumentException)
        {
            Show("Monitoring interrupted", e.Message, "#FFC170");
        }
        finally
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerChanged;
            Elapsed.Stop();
            if (recorder?.Active == true) Save(() =>
            {
                bool interrupted = gap || !cancel.IsCancellationRequested;
                StopRecording(Elapsed.ElapsedMilliseconds,interrupted);
                SaveStatus = interrupted ? "Saved · incomplete recording" : "Recording saved";
            });
            recorder = null;
            pending = null;
            Monitoring = false;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    public void Disconnect()
    {
        if (pending != null)
        {
            pending.Cancel();
            Show("Disconnecting", "Releasing the adapter.");
        }
    }
}
