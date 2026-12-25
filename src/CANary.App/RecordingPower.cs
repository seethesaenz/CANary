using System.Runtime.InteropServices;

namespace CANary.App;

// Recorder operations run on the WPF dispatcher, which owns the execution state.
internal sealed class RecordingPower : IDisposable
{
    private const uint Continuous = 0x80000000;
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    internal static IDisposable? Acquire() =>
        SetThreadExecutionState(Continuous | 1) == 0 ? null : new RecordingPower();

    public void Dispose() => SetThreadExecutionState(Continuous);
}
