#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;

namespace DesktopManager;

/// <summary>A confirmed window round trip. Explorer owns the button and may ignore the change.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.10240.0")]
internal static class TaskbarRefresh {
    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr handle);

    internal static WindowPosition Capture(WindowInfo target) {
        if (!DisplayRecoverySession.EligibleTarget(target) || !target.IsVisible || !target.IsTopLevel ||
            IsHungAppWindow(target.Handle)) {
            throw new InvalidOperationException("Choose a visible, responsive app window.");
        }
        var position = new WindowManager().GetWindowPosition(target);
        position.ThreadId = target.ThreadId;
        if (position.ProcessId != target.ProcessId || string.IsNullOrEmpty(position.ProcessName)) {
            throw new InvalidOperationException("This window is no longer available.");
        }
        return position;
    }

    internal static void TryRefresh(DisplayArrangement preview, TaskbarPlacement placement, WindowPosition before,
        WindowInfo? current, int observed, CancellationToken token) {
        var layout = DisplayArrangement.Read();
        if (current == null || current.Handle != before.Handle || layout.Key != preview.Key ||
            !preview.Displays.Select(d => (d.Number, d.Identity)).SequenceEqual(layout.Displays.Select(d => (d.Number, d.Identity)))) {
            throw new InvalidOperationException("The selected window or displays changed. Check again.");
        }
        var latest = TaskbarPlacement.Read(layout, current);
        if (latest.Buttons != placement.Buttons || latest.WindowDisplay != placement.WindowDisplay ||
            !latest.Bars.SequenceEqual(placement.Bars) || latest.TemporaryPosition(layout, before, observed) is not { } temporary) {
            throw new InvalidOperationException("Taskbar settings or displays changed. Check again.");
        }
        RoundTrip(layout.Key, before, temporary, token);
    }

    internal static void RoundTrip(string key, WindowPosition before, (int X, int Y) temporary, CancellationToken token) {
        var manager = new WindowManager();
        void Check(int x, int y) {
            DisplayRecoverySession.Verify(key);
            var live = manager.GetWindow(before.Handle, false, false, false, false);
            var now = live == null ? null : Capture(live);
            if (now == null || !DisplayRecoveryPlan.SameWindow(before, now) || now.State != WindowState.Normal ||
                now.Left != x || now.Top != y || now.Width != before.Width || now.Height != before.Height) {
                throw new InvalidOperationException("The window changed or refused the requested position.");
            }
        }

        void Move(int x, int y) {
            const int flags = MonitorNativeMethods.SWP_NOSIZE | MonitorNativeMethods.SWP_NOZORDER | MonitorNativeMethods.SWP_NOACTIVATE;
            if (!WindowDpiContext.Execute(() => MonitorNativeMethods.SetWindowPos(before.Handle, IntPtr.Zero, x, y, 0, 0, flags))) {
                throw new InvalidOperationException("Windows refused the move.");
            }
        }

        Check(before.Left, before.Top);
        // Cancel before departure only. Once dispatched, always attempt the guarded return.
        token.ThrowIfCancellationRequested();
        try {
            Move(temporary.X, temporary.Y);
            Check(temporary.X, temporary.Y);
            Move(before.Left, before.Top);
            Check(before.Left, before.Top);
        } catch (Exception ex) {
            throw new InvalidOperationException($"Check the window manually. Its original position was ({before.Left}, {before.Top}). {ex.Message}", ex);
        }
    }
}
#endif
