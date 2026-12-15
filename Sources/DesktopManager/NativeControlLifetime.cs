using System;
using System.Runtime.Versioning;
using System.Threading;

namespace DesktopManager;

/// <summary>Latch native destruction even if the numeric handle is reused between samples.</summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeControlLifetime : IDisposable {
    private readonly WindowEventWatcher _watcher;
    private long _destroyedAt = long.MaxValue;

    internal NativeControlLifetime(WindowInfo window, IntPtr handle, AutoResetEvent signal) {
        IntPtr root = window.Handle;
        _watcher = new WindowEventWatcher(WindowEventKinds.Destroyed, false, window.ProcessId, (_, change) => {
            if (change.Handle == handle || change.Handle == root) {
                Interlocked.CompareExchange(ref _destroyedAt, change.EventTick, long.MaxValue);
                signal.Set();
            }
        });
    }

    internal bool Destroyed => Interlocked.Read(ref _destroyedAt) != long.MaxValue;

    internal bool DestroyedBefore(uint deadline) {
        long tick = Interlocked.Read(ref _destroyedAt);
        // Both WinEvent times and the deadline are 32-bit uptime ticks. Watches
        // last at most one minute, so signed subtraction tolerates rollover.
        return tick != long.MaxValue && unchecked((int)((uint)tick - deadline)) < 0;
    }

    internal bool Synchronize(int remaining = 250) => _watcher.Synchronize(Math.Min(remaining, 250));

    public void Dispose() => _watcher.Dispose();
}
