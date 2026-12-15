using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using Windows.Graphics;

namespace DesktopManager.App;

internal static class VisualCue {
    internal static bool TryShow(int left, int top, int width, int height, string? number = null) {
        if (width < 2 || height < 2 || width > 32768 || height > 32768) {
            return false;
        }
        var window = new Window { Content = new Grid { Background = DisplayMap.Brush(0x146BCD),
            Children = { new TextBlock { Text = number ?? "", FontSize = 40, Foreground = DisplayMap.Brush(0xFFFFFF),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } } } };
        bool shown = false;
        try {
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            window.AppWindow.SetPresenter(presenter);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var style = MonitorNativeMethods.GetWindowLongPtr(hwnd, -20).ToInt64();
            MonitorNativeMethods.SetWindowLongPtr(hwnd, -20, new IntPtr((style & ~0x40000L) | 0x08000000 | 0x20 | 0x80 | 0x80000));
            SetLayeredWindowAttributes(hwnd, 0, 230, 2);
            SetWindowDisplayAffinity(hwnd, 0x11);
            window.AppWindow.MoveAndResize(new RectInt32(left, top, width, height));
            if (number == null) {
                IntPtr outer = CreateRectRgn(0, 0, width, height);
                IntPtr inner = CreateRectRgn(4, 4, Math.Max(4, width - 4), Math.Max(4, height - 4));
                try {
                    if (outer == IntPtr.Zero || inner == IntPtr.Zero || CombineRgn(outer, outer, inner, 4) == 0 || SetWindowRgn(hwnd, outer, true) == 0) {
                        DeleteObject(outer);
                        return false;
                    }
                } finally {
                    DeleteObject(inner);
                }
            }
            var timer = window.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(number == null ? 950 : 2000);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => window.Close();
            window.AppWindow.Show(false);
            timer.Start();
            shown = true;
            return true;
        } catch (COMException) {
            return false;
        } finally {
            if (!shown) {
                window.Close();
            }
        }
    }

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr result, IntPtr left, IntPtr right, int operation);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
}
