using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace DesktopManager.Cli;

/// <summary>
/// Asks Chromium browsers, and apps built on them, to describe their page. They list only their own buttons
/// until an accessibility client asks what is at a point inside the page.
/// </summary>
internal static class BrowserPage {
    private const uint Client = 0xFFFFFFFC;
    private static Guid _dispatch = new("00020400-0000-0000-C000-000000000046");

    internal static bool IsBrowser(IntPtr window) {
        var name = new StringBuilder(64);
        MonitorNativeMethods.GetClassName(window, name, name.Capacity);
        return name.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal);
    }

    /// <summary>Checks a grid of points for one that is on a monitor and has no other window on top.</summary>
    internal static bool IsShowing(IntPtr window) => WindowDpiContext.Execute(() => {
        if (MonitorNativeMethods.IsIconic(window) || !MonitorNativeMethods.GetWindowRect(window, out RECT bounds)) {
            return false;
        }
        const int cells = 24;
        for (int row = 0; row < cells; row++) {
            for (int column = 0; column < cells; column++) {
                var point = new MonitorNativeMethods.POINT {
                    x = bounds.Left + (bounds.Right - bounds.Left) * (2 * column + 1) / (2 * cells),
                    y = bounds.Top + (bounds.Bottom - bounds.Top) * (2 * row + 1) / (2 * cells)
                };
                var pixel = new RECT { Left = point.x, Top = point.y, Right = point.x + 1, Bottom = point.y + 1 };
                if (MonitorNativeMethods.MonitorFromRect(ref pixel, 0) != IntPtr.Zero &&
                    MonitorNativeMethods.GetAncestor(WindowFromPoint(point), MonitorNativeMethods.GA_ROOT) == window) {
                    return true;
                }
            }
        }
        return false;
    });

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(MonitorNativeMethods.POINT point);

    /// <summary>The call goes into the browser and has no timeout of its own, so the wait for it has one.</summary>
    internal static bool Ask(IntPtr window) {
        bool asked = false;
        var thread = new Thread(() => asked = AskNow(window)) { IsBackground = true, Name = "DesktopManager browser page" };
        thread.Start();
        return thread.Join(3000) && asked;
    }

    /// <summary>Asks the window itself, so it also works while other windows cover it.</summary>
    /// <returns>False when the window is not a Chromium window or did not answer.</returns>
    private static bool AskNow(IntPtr window) {
        if (!IsBrowser(window) || MonitorNativeMethods.IsIconic(window) || !MonitorNativeMethods.GetWindowRect(window, out RECT bounds)) {
            return false;
        }
        object? accessible = null;
        object? hit = null;
        try {
            if (AccessibleObjectFromWindow(window, Client, ref _dispatch, out accessible) != 0 || accessible == null) {
                return false;
            }
            // Below the middle there is page rather than tabs, address bar or bookmarks.
            hit = accessible.GetType().InvokeMember("accHitTest", BindingFlags.InvokeMethod, null, accessible,
                [bounds.Left + (bounds.Right - bounds.Left) / 2, bounds.Top + (bounds.Bottom - bounds.Top) * 7 / 10],
                System.Globalization.CultureInfo.InvariantCulture);
            return true;
        } catch (Exception ex) when (ex is COMException or TargetInvocationException or InvalidCastException or MissingMethodException) {
            return false;
        } finally {
            if (hit != null && Marshal.IsComObject(hit)) {
                Marshal.ReleaseComObject(hit);
            }
            if (accessible != null && Marshal.IsComObject(accessible)) {
                Marshal.ReleaseComObject(accessible);
            }
        }
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr window, uint id, ref Guid type,
        [MarshalAs(UnmanagedType.IDispatch)] out object? accessible);
}
