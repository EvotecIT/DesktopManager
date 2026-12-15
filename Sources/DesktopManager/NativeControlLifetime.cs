using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Threading;

namespace DesktopManager;

/// <summary>Latch native destruction even if the numeric handle is reused between samples.</summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeControlLifetime : IDisposable {
    private const int MaxPendingHandles = 4096;
    private readonly WindowEventWatcher _watcher;
    private readonly object _gate = new();
    private HashSet<IntPtr>? _pending;
    private bool _overflow;
    private IntPtr _handle;
    private long _destroyedAt = long.MaxValue;

    internal NativeControlLifetime(WindowInfo window, IntPtr handle, AutoResetEvent signal) {
        IntPtr root = window.Handle;
        _handle = handle;
        if (handle == IntPtr.Zero) {
            _pending = new HashSet<IntPtr>();
        }
        _watcher = new WindowEventWatcher(WindowEventKinds.Destroyed, false, window.ProcessId, (_, change) => {
            lock (_gate) {
                if (change.Handle == _handle || change.Handle == root) {
                    Interlocked.CompareExchange(ref _destroyedAt, change.EventTick, long.MaxValue);
                    signal.Set();
                } else if (_pending != null && !_overflow) {
                    // Before UI Automation returns a handle, any child could be
                    // the target. Bound storage even during heavy window churn.
                    _pending.Add(change.Handle);
                    _overflow = _pending.Count > MaxPendingHandles;
                }
            }
        });
    }

    // Consume the lookup history and start filtering under the same lock as
    // the callback. A zero result means only the root has a native lifetime.
    internal bool TryPin(IntPtr handle) {
        lock (_gate) {
            _handle = handle;
            bool lost = Destroyed || _pending?.Contains(handle) == true;
            _pending = null;
            if (_overflow && handle != IntPtr.Zero && !lost) {
                throw new InvalidOperationException("Too many native controls changed during lookup to verify the target.");
            }
            return !lost;
        }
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
