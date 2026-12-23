using System.Collections.Generic;

namespace DesktopManager.App.Core;

/// <summary>
/// Root configuration document for DesktopManager hotkey profiles.
/// </summary>
public sealed class HotkeyProfile {
    /// <summary>Schema version for migration decisions.</summary>
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Whether the profile should register hotkeys when the host starts.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Whether the hotkey host should register itself for Windows sign-in startup.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Whether closing the window should keep the hotkey host running in the notification area.</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Whether saved layout rules should be applied automatically when the app starts.</summary>
    public bool ApplyRulesOnStartup { get; set; }

    /// <summary>Whether rules marked to run when a window opens are active.</summary>
    public bool WindowOpenRulesEnabled { get; set; } = true;

    /// <summary>App colors: follow Windows, light or dark.</summary>
    public string Theme { get; set; } = AppThemes.System;

    /// <summary>Hotkey registration backend.</summary>
    public string HotkeyBackend { get; set; } = HotkeyBackendKinds.LowLevelKeyboardHook;

    /// <summary>Foreground process names where low-level hook chords should be captured exclusively.</summary>
    public List<string> LowLevelHookExclusiveProcessNames { get; set; } = HotkeyProfileDefaults.CreateDefaultExclusiveProcessNames();

    /// <summary>Friendly profile name shown in the tray application.</summary>
    public string ProfileName { get; set; } = "Workstation";

    /// <summary>Stable identities of displays that the next and previous actions step over.</summary>
    public List<string> SkippedDisplays { get; set; } = new();

    /// <summary>Configured functions in registration order.</summary>
    public List<HotkeyFunctionDefinition> Functions { get; set; } = new();

    /// <summary>Saved DisplayFusion-style layout profiles and window placement rules.</summary>
    public List<WindowLayoutProfileDefinition> Layouts { get; set; } = new();
}

/// <summary>
/// Supported app color choices.
/// </summary>
public static class AppThemes {
    /// <summary>Follow the Windows app mode.</summary>
    public const string System = "System";

    /// <summary>Always use light colors.</summary>
    public const string Light = "Light";

    /// <summary>Always use dark colors.</summary>
    public const string Dark = "Dark";
}

/// <summary>
/// Supported hotkey registration backend names.
/// </summary>
public static class HotkeyBackendKinds {
    /// <summary>Use the standard Windows RegisterHotKey API.</summary>
    public const string RegisterHotKey = "RegisterHotKey";

    /// <summary>Use the in-process low-level keyboard hook backend.</summary>
    public const string LowLevelKeyboardHook = "LowLevelKeyboardHook";

    /// <summary>Use the advanced out-of-process native hotkey host backend.</summary>
    public const string NativeHotkeyHost = "NativeHotkeyHost";
}
