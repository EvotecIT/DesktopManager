using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DesktopManager;

[SupportedOSPlatform("windows")]
internal static class GuardedPointer {
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(MonitorNativeMethods.POINT point);

    internal static ClickBaseline Describe(IntPtr handle) {
        DateTime capturedAt = DateTime.UtcNow;
        uint input = DesktopSessionService.GetLastInputTick();
        uint thread = MonitorNativeMethods.GetWindowThreadProcessId(handle, out uint pid);
        if (thread == 0 || pid == 0 || !MonitorNativeMethods.IsWindowVisible(handle) ||
            MonitorNativeMethods.IsIconic(handle) || !MonitorNativeMethods.IsWindowEnabled(handle) ||
            !MonitorNativeMethods.GetWindowRect(handle, out RECT bounds) ||
            !new MonitorSnapshotNative().TryGetDpi(bounds, out uint dpi, out _)) {
            throw new InvalidOperationException("Cannot verify a visible, enabled window and its DPI.");
        }
        using var process = Process.GetProcessById(checked((int)pid));
        return new ClickBaseline {
            CapturedAtUtc = capturedAt,
            LastInputTick = input,
            Handle = handle.ToInt64(),
            ProcessId = pid,
            ProcessName = process.ProcessName,
            ThreadId = thread,
            ProcessStartUtcTicks = process.StartTime.ToUniversalTime().Ticks,
            Bounds = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            Dpi = dpi
        };
    }

    internal static bool HitsWindow(IntPtr handle, int x, int y) {
        IntPtr hit = WindowFromPoint(new MonitorNativeMethods.POINT { x = x, y = y });
        return hit != IntPtr.Zero && MonitorNativeMethods.GetAncestor(hit, MonitorNativeMethods.GA_ROOT) == handle;
    }

    internal static bool IsIdle(IntPtr handle, uint input) {
        var info = new MonitorNativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<MonitorNativeMethods.GUITHREADINFO>() };
        if (!MonitorNativeMethods.GetGUIThreadInfo(0, ref info) || info.hwndActive != handle ||
            info.hwndCapture != IntPtr.Zero || info.hwndMenuOwner != IntPtr.Zero || info.hwndMoveSize != IntPtr.Zero) {
            return false;
        }
        const int middleButton = 4, extraButton1 = 5, extraButton2 = 6;
        foreach (int key in new[] { MonitorNativeMethods.VK_LBUTTON, MonitorNativeMethods.VK_RBUTTON, middleButton, extraButton1, extraButton2 }) {
            if ((MonitorNativeMethods.GetAsyncKeyState(key) & 0x8000) != 0) {
                return false;
            }
        }
        return NativeSessionTypingEnvironment.Instance.GetHeldModifiers().Count == 0 &&
            DesktopSessionService.GetLastInputTick() == input;
    }

    internal static WindowClickResult Dispatch(IntPtr handle, int x, int y, MouseButton button, uint input, WindowClickResult result) {
        if (!IsIdle(handle, input)) {
            return result.Reject("user-input", "interrupted");
        }
        if (!MonitorNativeMethods.SetCursorPos(x, y)) {
            return result.Reject("pointer-unavailable");
        }
        result.PointerPositioned = true;
        if (MonitorNativeMethods.GetForegroundWindow() != handle || !HitsWindow(handle, x, y) ||
            !MonitorNativeMethods.GetCursorPos(out var cursor) || cursor.x != x || cursor.y != y ||
            !IsIdle(handle, input)) {
            return result.Reject("input-changed", "interrupted");
        }

        bool left = button == MouseButton.Left;
        var events = new MonitorNativeMethods.INPUT[2];
        events[0].Type = events[1].Type = MonitorNativeMethods.INPUT_MOUSE;
        events[0].Data.Mouse.DwFlags = left ? MonitorNativeMethods.MOUSEEVENTF_LEFTDOWN : MonitorNativeMethods.MOUSEEVENTF_RIGHTDOWN;
        events[1].Data.Mouse.DwFlags = left ? MonitorNativeMethods.MOUSEEVENTF_LEFTUP : MonitorNativeMethods.MOUSEEVENTF_RIGHTUP;
        int size = Marshal.SizeOf<MonitorNativeMethods.INPUT>();
        uint count = MonitorNativeMethods.SendInput(2, events, size);
        if (count == 0) {
            return result.Reject("input-rejected");
        }
        if (count != 2) {
            // Release a possibly held button. Never replay the click.
            MonitorNativeMethods.SendInput(1, new[] { events[1] }, size);
            return result.Reject("partial-input", "outcome-unknown");
        }
        result.Outcome = "dispatched";
        return result;
    }
}
