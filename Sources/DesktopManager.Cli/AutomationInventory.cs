using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace DesktopManager.Cli;

internal sealed record AppWindow(string WindowHandle, uint ProcessId, string ProcessName) {
    public override string ToString() => $"{ProcessName}   {WindowHandle}";
}

internal sealed record AppElement(string? Handle, string? AutomationId, string Provider, string ClassName,
    string ControlType, int Left, int Top, int Width, int Height, bool? Enabled, bool? Visible) {
    public override string ToString() => $"{AutomationId ?? Handle}   ·   {(string.IsNullOrEmpty(ControlType) ? ClassName : ControlType)}";
    internal string Key => Handle ?? "id:" + AutomationId;
    internal DesktopControlSelector Select(IntPtr window) =>
        new(window, Handle == null ? IntPtr.Zero : DesktopHandleParser.Parse(Handle), Handle == null ? AutomationId : null);
}

internal sealed record AppInventory(AppWindow Window, AppElement[] Elements, bool Truncated, bool ProviderTimedOut, int Ambiguous) {
    internal static AppWindow[] List(Func<string, bool> allow) {
        var windows = new DesktopAutomationService().GetWindows(new WindowQueryOptions {
            IncludeCloaked = false, IncludeEmptyTitles = false, IsVisible = true
        });
        return windows.Select(w => Describe(w, allow)).OfType<AppWindow>().Take(128).ToArray();
    }

    private static AppWindow? Describe(WindowInfo window, Func<string, bool> allow) {
        try {
            using var process = Process.GetProcessById(checked((int)window.ProcessId));
            string name = process.ProcessName;
            if (allow(name) && !process.HasExited) {
                return new AppWindow($"0x{window.Handle.ToInt64():X}", window.ProcessId, name);
            }
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            // A disappearing or inaccessible process is not selectable.
        }
        return null;
    }

    internal static AppWindow Owner(IntPtr handle, Func<string, bool> allow) {
        var window = new DesktopAutomationService().GetWindow(handle, includeHidden: false, includeCloaked: false);
        return (window == null ? null : Describe(window, allow)) ?? throw new CommandLineException("Window unavailable or blocked.");
    }

    internal static AppInventory Read(IntPtr handle, Func<string, bool> allow, AppWindow? expected = null) {
        AppWindow owner = Owner(handle, allow);
        if (expected != null && expected != owner) {
            throw new CommandLineException("Window owner changed. Inspect again.");
        }

        var native = WindowDpiContext.Execute(() => new ControlEnumerator().EnumerateControlMetadata(handle));
        var provider = new UiAutomationControlService();
        var controls = provider.ReadInventory(handle, owner.ProcessId);
        var ids = controls.Where(c => !string.IsNullOrWhiteSpace(c.AutomationId))
            .GroupBy(c => c.AutomationId, StringComparer.Ordinal).ToArray();
        var unique = ids.Where(g => g.Count() == 1).Select(g => g.First()).ToList();
        var elements = new List<AppElement>();
        var seen = new HashSet<IntPtr>();
        foreach (var c in unique.Concat(native)) {
            bool hwnd = c.Handle != IntPtr.Zero;
            if (hwnd && (MonitorNativeMethods.GetWindowThreadProcessId(c.Handle, out uint pid) == 0 ||
                pid != owner.ProcessId || c.Handle == handle ||
                MonitorNativeMethods.GetAncestor(c.Handle, MonitorNativeMethods.GA_ROOT) != handle || !seen.Add(c.Handle))) {
                continue;
            }
            elements.Add(new AppElement(hwnd ? $"0x{c.Handle.ToInt64():X}" : null,
                string.IsNullOrWhiteSpace(c.AutomationId) ? null : c.AutomationId, c.Source.ToString(),
                c.ClassName, c.ControlType, c.Left, c.Top, c.Width, c.Height,
                hwnd ? MonitorNativeMethods.IsWindowEnabled(c.Handle) : c.IsEnabled,
                hwnd ? MonitorNativeMethods.IsWindowVisible(c.Handle) : !c.IsOffscreen));
            if (elements.Count > 128) {
                break;
            }
        }
        if (owner != Owner(handle, allow)) {
            throw new CommandLineException("Window changed during inspection.");
        }
        return new AppInventory(owner, elements.Take(128).ToArray(), elements.Count > 128, provider.LastOperationTimedOut, ids.Length - unique.Count);
    }

    internal object ChangesFrom(AppInventory baseline) {
        var before = baseline.Elements.ToDictionary(e => e.Key);
        var after = Elements.ToDictionary(e => e.Key);
        return new {
            added = Elements.Where(e => !before.ContainsKey(e.Key)).ToArray(),
            removed = baseline.Elements.Where(e => !after.ContainsKey(e.Key)).ToArray(),
            changed = Elements.Where(e => before.TryGetValue(e.Key, out var old) && old != e).ToArray(),
            incomplete = Truncated || baseline.Truncated || ProviderTimedOut || baseline.ProviderTimedOut || Ambiguous + baseline.Ambiguous > 0
        };
    }
}
