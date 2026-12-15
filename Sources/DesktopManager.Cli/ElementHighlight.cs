using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopManager.Cli;

internal static class ElementHighlight {
    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    internal static bool Show(DesktopControlSnapshot state) {
        if (state.IsVisible == false || state.Width is <= 0 or > 32768 || state.Height is <= 0 or > 32768) {
            return false;
        }
        bool shown = false;
        var thread = new Thread(() => {
            try {
                shown = WindowDpiContext.Execute(() => Draw(state));
            } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ExternalException or System.ComponentModel.Win32Exception) {
                shown = false;
            } finally {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return shown;
    }

    private static bool Draw(DesktopControlSnapshot state) {
        // WS_POPUP with NOACTIVATE, TRANSPARENT, TOOLWINDOW and TOPMOST.
        // HwndSource uses screen pixels, including negative monitor coordinates.
        var options = new HwndSourceParameters("DesktopManager outline", state.Width, state.Height) {
            WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = 0x08000000 | 0x20 | 0x80 | 0x08,
            UsesPerPixelOpacity = true,
            PositionX = state.Left, PositionY = state.Top
        };
        using var source = new HwndSource(options);
        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        source.RootVisual = new Border {
            BorderBrush = new SolidColorBrush(Color.FromRgb(10, 192, 154)),
            BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(4),
            IsHitTestVisible = false
        };
        _ = SetWindowDisplayAffinity(source.Handle, 0x11);
        const int showNoActivate = 0x40 | 0x10;
        if (!MonitorNativeMethods.SetWindowPos(source.Handle, new IntPtr(-1), state.Left, state.Top, state.Width, state.Height, showNoActivate)) {
            return false;
        }
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        return true;
    }
}
