using System;
using System.ComponentModel;
using System.Diagnostics;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
    /// <summary>Check foreground readiness without changing focus, moving the pointer or sending input.</summary>
    /// <remarks>Does not test control capabilities, point visibility or authorization. Every action must check again.</remarks>
    public DesktopInteractionReadiness DiagnoseInteraction(IntPtr windowHandle) =>
        DiagnoseInteraction(windowHandle, null);

    internal DesktopInteractionReadiness DiagnoseInteraction(IntPtr windowHandle, Func<string, bool>? allowProcess) {
        if (windowHandle == IntPtr.Zero) {
            return new DesktopInteractionReadiness("invalid-handle");
        }
        try {
            uint thread = MonitorNativeMethods.GetWindowThreadProcessId(windowHandle, out uint pid);
            if (thread == 0 || pid == 0 || MonitorNativeMethods.GetAncestor(windowHandle, MonitorNativeMethods.GA_ROOT) != windowHandle) {
                return new DesktopInteractionReadiness("window-unavailable");
            }
            using var owner = Process.GetProcessById(checked((int)pid));
            if (allowProcess != null && !allowProcess(owner.ProcessName)) {
                return new DesktopInteractionReadiness("process-blocked");
            }
            string? blocker = InspectForeground(windowHandle);
            if (owner.HasExited || MonitorNativeMethods.GetWindowThreadProcessId(windowHandle, out uint current) != thread || current != pid) {
                return new DesktopInteractionReadiness("window-unavailable");
            }
            return new DesktopInteractionReadiness(blocker);
        } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or OverflowException or NotSupportedException) {
            return new DesktopInteractionReadiness("window-unavailable");
        }
    }

    private static string? InspectForeground(IntPtr handle) {
        return ForegroundInteraction.TryStart(out uint input)
            ? ForegroundInteraction.Check(handle, input)
            : "input-unavailable";
    }
}
