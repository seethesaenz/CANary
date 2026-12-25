using CANary.Core;

namespace CANary.Diagnostics;

public abstract partial class Adapter
{
    public static void Monitor(Func<Adapter> open, ScanResult scan, IReadOnlyDictionary<SensorId, Priority> choices,
        Action<ScanRow> receive, Action<bool> recovering, CancellationToken token, Action<Exchange>? traffic = null, Func<int>? resumeGeneration = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool retrying = false;
        LiveMonitor? live = null;
        while (!deadline.IsCancellationRequested)
        {
            try
            {
                int generation = resumeGeneration?.Invoke() ?? 0;
                using var adapter = open();
                // Quarantine identification replies until the vehicle matches the scan.
                List<Exchange> probes = [];
                adapter.Traffic += probes.Add;
                if (live == null)
                {
                    live = adapter.StartMonitoring(scan, choices, deadline.Token);
                    recovering(false);
                }
                else
                {
                    adapter.Verify(scan, choices, deadline.Token);
                    live.Reconnect(adapter, clock.ElapsedMilliseconds);
                }
                adapter.Traffic -= probes.Add;
                if (traffic != null)
                {
                    foreach (var probe in probes) traffic(probe);
                    adapter.Traffic += traffic;
                }
                deadline.Token.ThrowIfCancellationRequested();
                long last = clock.ElapsedMilliseconds;
                while (true)
                {
                    void CheckResume()
                    {
                        if (resumeGeneration!=null && generation!=resumeGeneration())
                            throw new IOException("Windows resumed. Rechecking vehicle identity.");
                    }
                    CheckResume();
                    int delay = live.Poll(clock.ElapsedMilliseconds, row =>
                    {
                        CheckResume();
                        if (row.HasSample)
                        {
                            last = clock.ElapsedMilliseconds;
                            if (retrying)
                            {
                                deadline.Token.ThrowIfCancellationRequested();
                                deadline.CancelAfter(Timeout.Infinite);
                                retrying = false;
                                recovering(false);
                            }
                        }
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
                if (live == null) throw;
                if (!retrying)
                {
                    foreach (var id in choices.Keys)
                        receive(new(id.Module, "Live", "Gap", e.Message, ReadingState.NoData) { Sensor = id });
                    recovering(true);
                    if (!scan.Vins.Any()) throw new InvalidOperationException("VIN unknown. Check vehicle and scan again.");
                    deadline.CancelAfter(TimeSpan.FromSeconds(30));
                    retrying = true;
                }
                deadline.Token.WaitHandle.WaitOne(1000);
            }
        }
        token.ThrowIfCancellationRequested();
        throw new TimeoutException("Recovery timed out. Check the cable and ignition, then scan again.");
    }

    public LiveMonitor StartMonitoring(ScanResult scan, IReadOnlyDictionary<SensorId, Priority> selection,
        CancellationToken token)
    {
        Verify(scan, selection, token);
        return new LiveMonitor(this, selection);
    }

    private void Verify(ScanResult scan, IReadOnlyDictionary<SensorId, Priority> selection, CancellationToken token)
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

        private Adapter adapter;
        private Request? interrupted;
        internal void Reconnect(Adapter next, long now)
        {
            foreach (var request in requests) request.Due=now;
            if (interrupted != null && requests.Length > 1) interrupted.Due = now + 5000;
            adapter = next;
        }

        private readonly Request[] requests;

        internal LiveMonitor(Adapter adapter, IReadOnlyDictionary<SensorId, Priority> selection)
        {
            this.adapter = adapter;
            // One functional request can return several modules for the same PID.
            requests = selection.GroupBy(s => s.Key.Pid)
                .Select(g => new Request(g.Key, g.Select(s => s.Key.Module).ToArray(), g.Min(s => (int)s.Value)))
                .OrderBy(r => r.Interval).ToArray();
        }

        public long RequestMilliseconds { get; private set; }
        public long SchedulingDelayMilliseconds { get; private set; }
        private int highStreak;

        public int Poll(long elapsedMs, Action<ScanRow> receive, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Compare missed intervals, so low rates eventually outrank a busy high-rate sensor.
            long earliest = requests.Min(r => r.Due);
            if (earliest > elapsedMs) return (int)(earliest - elapsedMs);
            var next = requests.MaxBy(r => (elapsedMs - r.Due) / (double)r.Interval)!;

            var overdueHigh = requests.Where(r=>r.Interval==(int)Priority.High && r.Due<=elapsedMs);
            var overdueLower = requests.Where(r=>r.Interval!=(int)Priority.High && r.Due<=elapsedMs);
            if (highStreak < 3 && overdueHigh.MinBy(r=>r.Due) is {} high) next=high;
            else if (overdueLower.MinBy(r=>r.Due) is {} lower) next=lower;
            highStreak=next.Interval==(int)Priority.High ? Math.Min(3,highStreak+1) : 0;
            SchedulingDelayMilliseconds=elapsedMs-next.Due;
            long started = Environment.TickCount64;
            bool received = false;
            void Failure(ScanRow error)
            {
                if (error.Module != "EX")
                    receive(error with { Sensor = new(error.Module, next.Pid) });
            }
            // Preserve the schedule across a lost prompt. Let other PIDs run first on reconnect.
            interrupted = next;
            foreach (var (module, data) in adapter.Read($"01{next.Pid:X2}", next.Modules, Failure, token, retry: false))
            {
                var row = Measurements.Sample(module, next.Pid, data);
                received |= row.HasSample;
                receive(row);
            }

            interrupted = null;
            next.Failures = received ? 0 : Math.Min(5, next.Failures + 1);
            RequestMilliseconds = Environment.TickCount64 - started;
            next.Due = elapsedMs + Math.Min(5000, Math.Max(RequestMilliseconds, next.Interval << next.Failures));
            return 0;
        }
    }
}
