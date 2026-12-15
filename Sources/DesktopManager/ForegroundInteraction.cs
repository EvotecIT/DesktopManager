using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DesktopManager;

/// <summary>Samples foreground ownership and input without acquiring focus or installing hooks.</summary>
[SupportedOSPlatform("windows")]
internal static class ForegroundInteraction {
    private static readonly int[] PointerButtons = {
        MonitorNativeMethods.VK_LBUTTON, MonitorNativeMethods.VK_RBUTTON, (int)VirtualKey.VK_MBUTTON, 5, 6
    };

    internal static bool TryStart(out uint input) {
        try {
            input = DesktopSessionService.GetLastInputTick();
            return true;
        } catch (Win32Exception) {
            input = 0;
            return false;
        }
    }

    internal static string? Check(IntPtr handle, uint initialInput) {
        if (!MonitorNativeMethods.IsWindowVisible(handle) || MonitorNativeMethods.IsIconic(handle)) {
            return "window-hidden";
        }
        if (!MonitorNativeMethods.IsWindowEnabled(handle)) {
            return "window-disabled";
        }
        if (MonitorNativeMethods.GetForegroundWindow() != handle) {
            return "foreground-required";
        }
        var info = new MonitorNativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<MonitorNativeMethods.GUITHREADINFO>() };
        if (!MonitorNativeMethods.GetGUIThreadInfo(0, ref info)) {
            return "input-unavailable";
        }
        if (info.hwndActive != handle) {
            return "foreground-required";
        }
        if (info.hwndMenuOwner != IntPtr.Zero) {
            return "menu-active";
        }
        if (info.hwndMoveSize != IntPtr.Zero) {
            return "window-moving";
        }
        if (info.hwndCapture != IntPtr.Zero) {
            return "pointer-captured";
        }
        if (Held((int)VirtualKey.VK_ESCAPE)) {
            return "escape-held";
        }
        foreach (int key in PointerButtons) {
            if (Held(key)) {
                return "button-held";
            }
        }
        if (NativeSessionTypingEnvironment.Instance.GetHeldModifiers().Count != 0) {
            return "modifier-held";
        }
        if (!TryStart(out uint current)) {
            return "input-unavailable";
        }
        if (current != initialInput) {
            return "user-input";
        }
        return MonitorNativeMethods.GetForegroundWindow() == handle ? null : "foreground-required";
    }

    private static bool Held(int key) => (MonitorNativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;
}
