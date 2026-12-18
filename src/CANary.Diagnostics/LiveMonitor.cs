using CANary.Core;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    public static void Monitor(Func<Adapter> open, ScanResult scan, IReadOnlyDictionary<SensorId, Priority> choices,
        Action<ScanRow> receive, Action<bool> recovering, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool active = false, retrying = false;
        while (!deadline.IsCancellationRequested)
        {
            try
            {
                using var adapter = open();
                var live = adapter.StartMonitoring(scan, choices, deadline.Token);
                deadline.Token.ThrowIfCancellationRequested();
                deadline.CancelAfter(Timeout.Infinite);
                active = true;
                retrying = false;
                recovering(false);
                long last = clock.ElapsedMilliseconds;
                while (true)
                {
                    int delay = live.Poll(clock.ElapsedMilliseconds, row =>
                    {
                        if (row.State is ReadingState.Valid or ReadingState.Undecoded) last = clock.ElapsedMilliseconds;
                        receive(row);
                    }, deadline.Token);
                    if (clock.ElapsedMilliseconds - last > 5000) throw new IOException("No live replies.");
                    if (delay > 0) deadline.Token.WaitHandle.WaitOne(delay);
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                token.ThrowIfCancellationRequested();
                if (active)
                {
                    foreach (var id in choices.Keys)
                        receive(new(id.Module, "Live", "Gap", e.Message, ReadingState.NoData) { Sensor = id });
                    if (!scan.Vins.Any()) throw new InvalidOperationException("VIN unknown. Check vehicle and scan again.");
                    recovering(true);
                    deadline.CancelAfter(TimeSpan.FromSeconds(30));
                    active = false;
                    retrying = true;
                }
                else if (!retrying) throw;
                deadline.Token.WaitHandle.WaitOne(1000);
            }
        }
        token.ThrowIfCancellationRequested();
        throw new TimeoutException("Recovery timed out. Check the cable and ignition, then scan again.");
    }

    public LiveMonitor StartMonitoring(ScanResult scan, IReadOnlyDictionary<SensorId, Priority> selection,
        CancellationToken token)
    {
        var available = scan.Sensors.Select(r => r.Sensor!).ToHashSet();
        if (selection.Count == 0 || selection.Any(s => !available.Contains(s.Key) || !Enum.IsDefined(s.Value)
            || s.Key.Pid is < 1 or > 255 || s.Key.Pid % 32 == 0))
            throw new ArgumentException("Choose supported live parameters from the current scan.");

        var connection = Connect(token);
        if (selection.Keys.Any(key => !connection.Support.ContainsKey(key.Module)))
            throw new IOException("The responding modules changed. Scan again before monitoring.");
        var vins = scan.Vins.ToArray();
        if (vins.Length > 0)
        {
            var current = Read("0902", vins.Select(r => r.Module), _ => { }, token)
                .Select(r => Measurements.VehicleInfo(r.Module, 2, r.Data)).ToArray();
            if (vins.Any(v => !current.Any(c => c.Module == v.Module && c.Value == v.Value)))
                throw new InvalidOperationException("Vehicle identity changed or could not be verified. Scan again.");
        }
        return new LiveMonitor(this, selection);
    }

    public sealed class LiveMonitor
    {
        private sealed class Request(int pid, string[] modules, int interval)
        {
            public readonly int Pid = pid;
            public readonly string[] Modules = modules;
            public readonly int Interval = interval;
            public long Due;
            public int Failures;
        }

        private readonly Adapter adapter;
        private readonly Request[] requests;

        internal LiveMonitor(Adapter adapter, IReadOnlyDictionary<SensorId, Priority> selection)
        {
            this.adapter = adapter;
            // One functional request can return several modules for the same PID.
            requests = selection.GroupBy(s => s.Key.Pid)
                .Select(g => new Request(g.Key, g.Select(s => s.Key.Module).ToArray(), g.Min(s => (int)s.Value)))
                .OrderBy(r => r.Interval).ToArray();
        }

        public int Poll(long elapsedMs, Action<ScanRow> receive, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var next = requests.MinBy(r => r.Due)!;
            if (next.Due > elapsedMs) return (int)(next.Due - elapsedMs);

            long started = Environment.TickCount64;
            bool received = false;
            void Failure(ScanRow error)
            {
                if (error.Module != "EX")
                    receive(error with { Sensor = new(error.Module, next.Pid) });
            }
            foreach (var (module, data) in adapter.Read($"01{next.Pid:X2}", next.Modules, Failure, token, retry: false))
            {
                var row = Measurements.Sample(module, next.Pid, data);
                received |= row.State is ReadingState.Valid or ReadingState.Undecoded;
                receive(row);
            }

            next.Failures = received ? 0 : Math.Min(5, next.Failures + 1);
            long duration = Environment.TickCount64 - started;
            next.Due = elapsedMs + Math.Min(5000, Math.Max(duration * 2, next.Interval << next.Failures));
            return 0;
        }
    }
}
