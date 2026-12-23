using System.Diagnostics.CodeAnalysis;

namespace DesktopManager.App.Core;

/// <summary>
/// Converts profile window actions into reusable DesktopManager placement requests.
/// </summary>
public static class WindowHotkeyPlacementRequestFactory {
    /// <summary>
    /// Creates a placement request for a profile window action.
    /// </summary>
    /// <param name="action">Profile window action.</param>
    /// <param name="targetWindowHandle">Window handle captured by the hotkey backend.</param>
    /// <returns>A placement request that can be executed by <see cref="global::DesktopManager.WindowPlacementService"/>.</returns>
    public static global::DesktopManager.WindowPlacementRequest Create(WindowHotkeyActionDefinition action, IntPtr targetWindowHandle) =>
        Create(action, targetWindowHandle, FindDisplay);

    internal static global::DesktopManager.WindowPlacementRequest Create(WindowHotkeyActionDefinition action, IntPtr targetWindowHandle,
        Func<WindowHotkeyActionDefinition, int?> findDisplay) {
        if (action == null) {
            throw new ArgumentNullException(nameof(action));
        }

        bool exactPlacement = string.Equals(action.Placement, WindowPlacements.ExactRectangle, StringComparison.OrdinalIgnoreCase);
        bool savedDisplay = !exactPlacement && !string.IsNullOrWhiteSpace(action.MonitorStableKey);
        int? index = exactPlacement ? null : savedDisplay ? findDisplay(action) : action.MonitorIndex;
        return new global::DesktopManager.WindowPlacementRequest {
            TargetWindowHandle = targetWindowHandle,
            // A saved display that is not connected leaves the window on its current display.
            MonitorTarget = savedDisplay && index == null ? global::DesktopManager.WindowMonitorTargetKind.Current : ParseMonitorTarget(action.Monitor),
            MonitorIndex = index,
            Placement = ParsePlacement(action),
            ExactLeft = exactPlacement ? action.ExactLeft : null,
            ExactTop = exactPlacement ? action.ExactTop : null,
            ExactWidth = exactPlacement ? action.ExactWidth : null,
            ExactHeight = exactPlacement ? action.ExactHeight : null,
            VerifyAfterAction = action.VerifyAfterAction
        };
    }

    private static global::DesktopManager.WindowMonitorTargetKind ParseMonitorTarget(string monitor) {
        return MonitorTargets.TryParse(monitor, out global::DesktopManager.WindowMonitorTargetKind target)
            ? target
            : throw new InvalidOperationException($"Unsupported monitor target '{monitor}'.");
    }

    // Monitor topology still uses built-in COM. Native AOT hosts reach the catch below and keep the stored monitor index.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Topology failures fall back to the stored monitor index.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Topology failures fall back to the stored monitor index.")]
    private static int? FindDisplay(WindowHotkeyActionDefinition action) {
        try {
            global::DesktopManager.MonitorTopologySnapshot topology = new global::DesktopManager.Monitors().GetMonitorTopology(refresh: true);
            global::DesktopManager.MonitorTopologyItem? item = topology.Items.FirstOrDefault(item =>
                string.Equals(item.Identity.StableKey, action.MonitorStableKey, StringComparison.OrdinalIgnoreCase));
            // Windows may have given the saved number to another display, so its saved number is not used.
            return item?.Monitor.Index;
        } catch {
            return action.MonitorIndex;
        }
    }

    private static global::DesktopManager.WindowPlacementKind ParsePlacement(WindowHotkeyActionDefinition action) {
        return WindowPlacements.TryParse(action.Placement, out global::DesktopManager.WindowPlacementKind placement)
            ? placement
            : throw new InvalidOperationException($"Unsupported window placement '{action.Placement}'.");
    }
}
