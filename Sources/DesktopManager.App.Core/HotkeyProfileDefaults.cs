namespace DesktopManager.App.Core;

/// <summary>
/// Provides the first-run DesktopManager hotkey profile.
/// </summary>
public static class HotkeyProfileDefaults {
    private static readonly string[] DefaultExclusiveProcessNames = [
        "RemoteDesktopManager",
        "Devolutions.RemoteDesktopManager",
        "mstsc"
    ];

    /// <summary>
    /// Creates a default profile for window movement using the current monitor layout.
    /// </summary>
    /// <returns>A new default profile instance.</returns>
    public static HotkeyProfile CreateDefaultProfile() {
        return new HotkeyProfile {
            SchemaVersion = 1,
            Enabled = true,
            ProfileName = "Desktop shortcuts",
            HotkeyBackend = HotkeyBackendKinds.LowLevelKeyboardHook,
            LowLevelHookExclusiveProcessNames = CreateDefaultExclusiveProcessNames(),
            Functions = {
                CreateMonitorMove("move-top-left-maximize", "Move Window to Top Left Monitor", "Ctrl+Alt+Shift+5", MonitorTargets.TopLeft),
                CreateMonitorMove("move-top-right-maximize", "Move Window to Top Right Monitor", "Ctrl+Alt+Shift+6", MonitorTargets.TopRight),
                CreateMonitorMove("move-bottom-left-maximize", "Move Window to Bottom Left Monitor", "Ctrl+Alt+Shift+7", MonitorTargets.BottomLeft),
                CreateMonitorMove("move-bottom-right-maximize", "Move Window to Bottom Right Monitor", "Ctrl+Alt+Shift+8", MonitorTargets.BottomRight),
                CreateMonitorPlacement("move-top-left-left-half", "Move Window to Top Left Monitor Left Half", "Ctrl+Alt+Shift+1", MonitorTargets.TopLeft, WindowPlacements.LeftHalf),
                CreateMonitorPlacement("move-top-left-right-half", "Move Window to Top Left Monitor Right Half", "Ctrl+Alt+Shift+2", MonitorTargets.TopLeft, WindowPlacements.RightHalf),
                CreateMonitorPlacement("move-top-right-left-half", "Move Window to Top Right Monitor Left Half", "Ctrl+Alt+Shift+3", MonitorTargets.TopRight, WindowPlacements.LeftHalf),
                CreateMonitorPlacement("move-top-right-right-half", "Move Window to Top Right Monitor Right Half", "Ctrl+Alt+Shift+4", MonitorTargets.TopRight, WindowPlacements.RightHalf),
                CreateWindowManagement("maximize-active-window", "Maximize Active Window", "Ctrl+Alt+Shift+9", WindowPlacements.Maximize)
            }
        };
    }

    /// <summary>
    /// Creates the default foreground process list where hook chords should be consumed before remote clients forward them.
    /// </summary>
    /// <returns>A mutable list of process names.</returns>
    public static List<string> CreateDefaultExclusiveProcessNames() {
        return new List<string>(DefaultExclusiveProcessNames);
    }

    /// <summary>
    /// Applies runtime defaults to profiles created by earlier proof builds.
    /// </summary>
    /// <param name="profile">Profile to normalize.</param>
    public static void ApplyRuntimeDefaults(HotkeyProfile profile) {
        if (profile == null) {
            throw new ArgumentNullException(nameof(profile));
        }

        if (string.IsNullOrWhiteSpace(profile.HotkeyBackend)) {
            profile.HotkeyBackend = HotkeyBackendKinds.LowLevelKeyboardHook;
        }

        profile.LowLevelHookExclusiveProcessNames ??= CreateDefaultExclusiveProcessNames();
        profile.Layouts ??= new List<WindowLayoutProfileDefinition>();
        profile.SkippedDisplays ??= new List<string>();

        foreach (HotkeyFunctionDefinition? function in profile.Functions ?? new List<HotkeyFunctionDefinition>()) {
            ReleaseUnidentifiedMonitor(function?.WindowAction);
        }

        foreach (WindowLayoutProfileDefinition? layout in profile.Layouts) {
            foreach (WindowRuleDefinition? rule in layout?.Rules ?? new List<WindowRuleDefinition>()) {
                ReleaseUnidentifiedMonitor(rule?.Action);
            }
        }
    }

    /// <summary>
    /// Lets a named corner win over a monitor number saved without a stable identity.
    /// Windows can renumber displays, so the number alone may now mean a different monitor.
    /// </summary>
    private static void ReleaseUnidentifiedMonitor(WindowHotkeyActionDefinition? action) {
        if (action?.MonitorIndex == null ||
            !string.IsNullOrWhiteSpace(action.MonitorStableKey) ||
            string.Equals(action.Monitor, MonitorTargets.Current, StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        action.MonitorIndex = null;
    }

    private static HotkeyFunctionDefinition CreateMonitorMove(string id, string name, string hotkey, string monitor) {
        return CreateMonitorPlacement(id, name, hotkey, monitor, WindowPlacements.Maximize);
    }

    private static HotkeyFunctionDefinition CreateMonitorPlacement(
        string id,
        string name,
        string hotkey,
        string monitor,
        string placement) {
        return new HotkeyFunctionDefinition {
            Id = id,
            Name = name,
            Category = "Custom Functions",
            Hotkey = hotkey,
            WindowAction = new WindowHotkeyActionDefinition {
                Target = WindowTargets.ActiveWindow,
                Monitor = monitor,
                Placement = placement,
                VerifyAfterAction = true
            }
        };
    }

    private static HotkeyFunctionDefinition CreateWindowManagement(string id, string name, string hotkey, string placement) {
        return new HotkeyFunctionDefinition {
            Id = id,
            Name = name,
            Category = "Window Management",
            Hotkey = hotkey,
            WindowAction = new WindowHotkeyActionDefinition {
                Target = WindowTargets.ActiveWindow,
                Monitor = MonitorTargets.Current,
                Placement = placement,
                VerifyAfterAction = true
            }
        };
    }
}
