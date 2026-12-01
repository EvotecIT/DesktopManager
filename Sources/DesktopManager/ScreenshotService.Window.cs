using System.Drawing;

namespace DesktopManager;

public static partial class ScreenshotService {
    /// <summary>
    /// Captures a screenshot of a window.
    /// </summary>
    /// <param name="hwnd">Window handle.</param>
    /// <returns>A frame containing the screenshot.</returns>
    public static DesktopFrame CaptureWindow(IntPtr hwnd) {
        return CaptureWindowDetailed(hwnd, new WindowCaptureOptions { AllowDesktopFallback = true }).Frame;
    }

    /// <summary>Captures a window with provenance. By default, desktop fallback is disabled.</summary>
    /// <param name="hwnd">Target window handle.</param>
    /// <param name="options">Capture policy, including explicit desktop fallback.</param>
    /// <returns>A frame with physical pixel dimensions, physical screen bounds, backend and fallback information.</returns>
    /// <remarks>Temporarily uses per-monitor DPI awareness on Windows 10 1607 and later, restoring the calling thread before returning or throwing.</remarks>
    public static WindowCaptureResult CaptureWindowDetailed(IntPtr hwnd, WindowCaptureOptions? options = null) {
        return WindowDpiContext.Execute(() => CaptureWindowCore(hwnd, options));
    }

    private static WindowCaptureResult CaptureWindowCore(IntPtr hwnd, WindowCaptureOptions? options) {
        if (hwnd == IntPtr.Zero) {
            throw new ArgumentException("Invalid window handle", nameof(hwnd));
        }

        if (!MonitorNativeMethods.GetWindowRect(hwnd, out RECT rect)) {
            throw new InvalidOperationException("Failed to get window bounds");
        }

        int width = rect.Right - rect.Left;
        int height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) {
            throw new InvalidOperationException("The target window does not have a visible size.");
        }

        var bounds = new Rectangle(rect.Left, rect.Top, width, height);
        DesktopFrame? frame = WindowsFrameCapture.CaptureWindow(hwnd, width, height);
        bool dark = frame != null && LooksSuspiciouslyBlack(frame);
        if (frame != null && (!dark || options?.AllowDesktopFallback != true)) {
            return new WindowCaptureResult(frame, WindowCaptureBackend.PrintWindow, bounds, null, dark);
        }
        if (options?.AllowDesktopFallback != true) {
            throw new InvalidOperationException("PrintWindow did not supply an image and desktop fallback is disabled.");
        }

        DesktopFrame fallback = CaptureRegion(rect.Left, rect.Top, width, height, out Rectangle capturedBounds);
        bool fallbackDark = LooksSuspiciouslyBlack(fallback);
        if (frame != null && fallbackDark) {
            return new WindowCaptureResult(frame, WindowCaptureBackend.PrintWindow, bounds, null, dark);
        }
        return new WindowCaptureResult(fallback, WindowCaptureBackend.Desktop, capturedBounds,
            frame == null ? "PrintWindowFailed" : "PrintWindowWasDark", fallbackDark);
    }

    /// <summary>
    /// Captures a screenshot of a window control.
    /// </summary>
    /// <param name="hwnd">Control handle.</param>
    /// <returns>A frame containing the screenshot.</returns>
    public static DesktopFrame CaptureControl(IntPtr hwnd) {
        return CaptureWindow(hwnd);
    }

}
