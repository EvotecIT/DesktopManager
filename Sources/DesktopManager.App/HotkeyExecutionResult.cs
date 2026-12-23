using DesktopManager.App.Core;

namespace DesktopManager.App;

/// <summary>What a hotkey did, for the activity list and the Hotkeys page.</summary>
internal sealed record HotkeyRun(HotkeyFunctionDefinition Function, DateTimeOffset Time, string? WindowTitle, string? Error) {
    internal string Message => Error == null ? $"{Function.Name}: “{WindowTitle}” placed." : $"{Function.Name}: {Error}";
}

internal sealed record HotkeyExecutionResult(string WindowTitle, IntPtr WindowHandle, bool Verified, int Attempts, string DiagnosticPath);
