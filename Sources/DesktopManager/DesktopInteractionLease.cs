using System;
using System.Threading;

namespace DesktopManager;

// A named event exists while any cooperating holder keeps its handle open.
// Unlike a thread-owned mutex, it can outlive a timed-out caller and be
// released by the provider worker. Windows closes the handles on process exit.
internal sealed class DesktopInteractionLease : IDisposable {
    private sealed class Ownership {
        internal EventWaitHandle? Window;
        internal EventWaitHandle? Foreground;
        internal int References = 1;
    }

    private readonly Ownership _owner;
    private bool _disposed;

    private DesktopInteractionLease(Ownership owner) => _owner = owner;

    internal static DesktopInteractionLease? TryAcquire(IntPtr window, DesktopInteractionMode mode) {
        var owner = new Ownership();
        var lease = new DesktopInteractionLease(owner);
        if (mode == DesktopInteractionMode.Preview) {
            return lease;
        }
        try {
            owner.Window = Take($"Window.{window.ToInt64():X}");
            if (owner.Window != null) {
                if (mode == DesktopInteractionMode.Background) {
                    return lease;
                }
                owner.Foreground = Take("Foreground");
                if (owner.Foreground != null) {
                    return lease;
                }
            }
        } catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or System.IO.IOException) {
            // Fail closed on a name collision or inaccessible object.
        }
        lease.Dispose();
        return null;
    }

    private static EventWaitHandle? Take(string key) {
        var handle = new EventWaitHandle(false, EventResetMode.ManualReset,
            @"Local\DesktopManager.Interaction." + key, out bool created);
        if (created) {
            return handle;
        }
        handle.Dispose();
        return null;
    }

    /// <summary>True while someone else, such as a slow provider, still holds this lease.</summary>
    internal bool IsRetained {
        get {
            lock (_owner) {
                return _owner.References > (_disposed ? 0 : 1);
            }
        }
    }

    internal DesktopInteractionLease Retain() {
        lock (_owner) {
            if (_disposed) {
                throw new ObjectDisposedException(nameof(DesktopInteractionLease));
            }
            _owner.References++;
            return new DesktopInteractionLease(_owner);
        }
    }

    public void Dispose() {
        lock (_owner) {
            if (_disposed) {
                return;
            }
            _disposed = true;
            if (--_owner.References == 0) {
                _owner.Foreground?.Dispose();
                _owner.Window?.Dispose();
            }
        }
    }
}
