#if NET10_0_OR_GREATER && WINDOWS
using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;

namespace DesktopManager;

internal enum TaskbarButtons { Unknown, Primary, All, PrimaryAndWindow, Window }

// Explorer exposes the bars and the preference, but an app icon can represent many windows.
// Only the user can supply the display where they actually saw this window's running preview.
internal sealed record TaskbarPlacement(int WindowDisplay, int PrimaryDisplay, TaskbarButtons Buttons, int[] Bars) {
    internal bool? ExpectedOn(int display) {
        if (!Bars.Contains(display) || !Bars.Contains(PrimaryDisplay) || WindowDisplay <= 0 ||
            (Buttons != TaskbarButtons.Primary && !Bars.Contains(WindowDisplay))) {
            return null;
        }
        return Buttons switch {
            TaskbarButtons.Primary => display == PrimaryDisplay,
            TaskbarButtons.All => true,
            TaskbarButtons.PrimaryAndWindow => display == PrimaryDisplay || display == WindowDisplay,
            TaskbarButtons.Window => display == WindowDisplay,
            _ => null
        };
    }

    internal static TaskbarButtons Preference(int? enabled, int? mode, bool secondaryFound) {
        if (enabled == 0) { return secondaryFound ? TaskbarButtons.Unknown : TaskbarButtons.Primary; }
        if (enabled is not (null or 1) || !secondaryFound) { return TaskbarButtons.Unknown; }
        return mode switch {
            0 => TaskbarButtons.All,
            1 => TaskbarButtons.PrimaryAndWindow,
            2 => TaskbarButtons.Window,
            _ => TaskbarButtons.Unknown
        };
    }

    internal static TaskbarButtons ReadPreference(bool secondaryFound) {
        try {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return Preference(key?.GetValue("MMTaskbarEnabled") as int?, key?.GetValue("MMTaskbarMode") as int?, secondaryFound);
        } catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) {
            return TaskbarButtons.Unknown;
        }
    }

    internal static TaskbarPlacement Read(DisplayArrangement layout, WindowInfo? window) {
        var primary = layout.Displays.Single(d => d.Primary).Number;
        var source = window == null || window.State == WindowState.Minimize ? null :
            layout.Displays.SingleOrDefault(d => d.Index >= 0 && d.Index == window.MonitorIndex);
        var bars = new TaskbarService().GetTaskbars();
        var numbers = layout.Displays.Where(d => d.Index >= 0 && bars.Any(b => b.MonitorIndex == d.Index))
            .Select(d => d.Number).Order().ToArray();
        return new(source?.Number ?? 0, primary, ReadPreference(numbers.Any(n => n != primary)), numbers);
    }

    internal (int X, int Y)? TemporaryPosition(DisplayArrangement layout, WindowPosition window, int observed) {
        if (ExpectedOn(observed) != false || ExpectedOn(WindowDisplay) != true ||
            window.State != WindowState.Normal || window.Width <= 0 || window.Height <= 0) {
            return null;
        }
        var from = layout.Displays.Single(d => d.Number == WindowDisplay);
        var to = layout.Displays.Single(d => d.Number == observed);
        var area = to.Work;
        if (from.DpiX is not > 0 || from.DpiY is not > 0 || from.DpiX != to.DpiX || from.DpiY != to.DpiY ||
            window.Left < from.Bounds.Left || window.Top < from.Bounds.Top ||
            window.Right > from.Bounds.Right || window.Bottom > from.Bounds.Bottom ||
            window.Width > area.Right - area.Left || window.Height > area.Bottom - area.Top) {
            return null;
        }
        return (area.Left + (area.Right - area.Left - window.Width) / 2,
            area.Top + (area.Bottom - area.Top - window.Height) / 2);
    }
}
#endif
