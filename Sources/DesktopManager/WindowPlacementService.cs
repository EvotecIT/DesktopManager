using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DesktopManager;

/// <summary>
/// Executes reusable reliable window placement operations for apps, command-line tools, and PowerShell surfaces.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WindowPlacementService {
    private readonly WindowManager _windowManager;
    private readonly Monitors _monitors;

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowPlacementService"/> class.
    /// </summary>
    public WindowPlacementService()
        : this(new Monitors()) {
    }

    private WindowPlacementService(Monitors monitors)
        : this(new WindowManager(monitors), monitors) {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="WindowPlacementService"/> class.
    /// </summary>
    /// <param name="windowManager">Window manager used to query and mutate windows.</param>
    /// <param name="monitors">Monitor provider used to resolve target monitors.</param>
    public WindowPlacementService(WindowManager windowManager, Monitors monitors) {
        _windowManager = windowManager ?? throw new ArgumentNullException(nameof(windowManager));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
    }

    /// <summary>
    /// Applies the requested placement to a window and returns observed snapshots and verification status.
    /// </summary>
    /// <param name="request">Placement request.</param>
    /// <returns>The observed placement result.</returns>
    public WindowPlacementResult Apply(WindowPlacementRequest request) {
        if (request == null) {
            throw new ArgumentNullException(nameof(request));
        }

        ValidateRequest(request);
        // Window, monitor and target rectangles are compared and applied as physical pixels.
        return WindowDpiContext.Execute(() => ApplyCore(request));
    }

    private WindowPlacementResult ApplyCore(WindowPlacementRequest request) {
        var snapshots = new List<WindowPlacementSnapshot>();
        WindowInfo window = ResolveTargetWindow(request.TargetWindowHandle);
        request.VerifyTarget?.Invoke(window);
        IntPtr resolvedHandle = window.Handle;
        AddSnapshot(snapshots, "resolved", window);

        WindowPlacementResult? lastResult = null;
        bool verified = true;
        int maxAttempts = Math.Max(1, request.MaxAttempts);
        for (int attempt = 1; attempt <= maxAttempts; attempt++) {
            window = RefreshWindow(resolvedHandle, request);
            AddSnapshot(snapshots, $"attempt-{attempt}-before", window);
            Monitor? targetMonitor = RequiresTargetMonitor(request.Placement)
                ? ResolveTargetMonitor(request, window)
                : null;

            if (request.VerifyTarget != null) {
                window = RefreshWindow(resolvedHandle, request);
            }
            if (request.Placement == WindowPlacementKind.ExactRectangle) {
                ApplyExactRectangle(window, request, snapshots, attempt);
            } else {
                ApplyPlacement(window, targetMonitor, request, snapshots, attempt);
            }

            verified = !request.VerifyAfterAction || VerifyPlacement(resolvedHandle, request, targetMonitor);
            WindowInfo observed = RefreshWindow(resolvedHandle, request);
            AddSnapshot(snapshots, $"attempt-{attempt}-observed", observed);

            lastResult = new WindowPlacementResult(
                request.TargetWindowHandle,
                resolvedHandle,
                observed,
                verified,
                attempt,
                snapshots.ToArray());

            if (verified) {
                return lastResult;
            }
        }

        return lastResult ?? throw new InvalidOperationException("Window placement was not executed.");
    }

    private static void ValidateRequest(WindowPlacementRequest request) {
        if (request.Placement == WindowPlacementKind.ExactRectangle && !request.HasExactRectangle) {
            throw new ArgumentException("Exact rectangle placement requires left, top, width, and height.", nameof(request));
        }

        if (request.Placement == WindowPlacementKind.ExactRectangle &&
            (request.ExactWidth.GetValueOrDefault() <= 0 || request.ExactHeight.GetValueOrDefault() <= 0)) {
            throw new ArgumentOutOfRangeException(nameof(request), "Exact rectangle width and height must be greater than zero.");
        }

        if (request.VerificationIntervalMilliseconds <= 0) {
            throw new ArgumentOutOfRangeException(nameof(request), "Verification interval must be greater than zero.");
        }

        if (request.VerificationTimeoutMilliseconds < 0) {
            throw new ArgumentOutOfRangeException(nameof(request), "Verification timeout cannot be negative.");
        }
    }

    internal static bool RequiresTargetMonitor(WindowPlacementKind placement) {
        return placement != WindowPlacementKind.ExactRectangle &&
            placement != WindowPlacementKind.Restore;
    }

    private WindowInfo ResolveTargetWindow(IntPtr targetWindowHandle) {
        if (targetWindowHandle != IntPtr.Zero) {
            IntPtr rootHandle = WindowManager.GetRootWindowHandle(targetWindowHandle);
            WindowInfo? capturedWindow = _windowManager.GetWindow(
                rootHandle,
                includeHidden: true,
                includeCloaked: true,
                includeOwned: true,
                includeEmptyTitles: true);

            if (capturedWindow != null) {
                return capturedWindow;
            }

            throw new InvalidOperationException($"Window 0x{rootHandle.ToInt64():X} could not be resolved.");
        }

        return _windowManager.GetActiveWindow(
            includeHidden: true,
            includeCloaked: true,
            includeOwned: true,
            includeEmptyTitles: true) ?? throw new InvalidOperationException("Active window could not be resolved.");
    }

    private WindowInfo RefreshWindow(IntPtr handle, WindowPlacementRequest request) {
        var current = _windowManager.GetWindow(
            handle,
            includeHidden: true,
            includeCloaked: true,
            includeOwned: true,
            includeEmptyTitles: true) ?? throw new InvalidOperationException($"Window 0x{handle.ToInt64():X} could not be resolved.");
        request.VerifyTarget?.Invoke(current);
        return current;
    }

    private void ApplyExactRectangle(WindowInfo window, WindowPlacementRequest request, List<WindowPlacementSnapshot> snapshots, int attempt) {
        _windowManager.RestoreWindow(window);
        WaitForRestoredWindow(window.Handle, request);
        AddSnapshot(snapshots, $"attempt-{attempt}-after-restore", RefreshWindow(window.Handle, request));

        WindowInfo restored = RefreshWindow(window.Handle, request);
        _windowManager.SetWindowRectangle(
            restored,
            request.ExactLeft!.Value,
            request.ExactTop!.Value,
            request.ExactWidth!.Value,
            request.ExactHeight!.Value);
        AddSnapshot(snapshots, $"attempt-{attempt}-after-move", RefreshWindow(window.Handle, request));
    }

    private Monitor? ResolveTargetMonitor(WindowPlacementRequest request, WindowInfo window) {
        List<Monitor> connectedMonitors = _monitors.GetMonitors(connectedOnly: true, refresh: true);
        Monitor? explicitMonitor = request.MonitorIndex.HasValue
            ? connectedMonitors.FirstOrDefault(monitor => monitor.Index == request.MonitorIndex.Value)
            : null;

        if (explicitMonitor != null) {
            return explicitMonitor;
        }

        if (request.MonitorIndex.HasValue) {
            throw new InvalidOperationException($"Monitor index {request.MonitorIndex.Value} was not found.");
        }

        if (request.MonitorTarget == WindowMonitorTargetKind.Current) {
            return ResolveCurrentMonitor(window);
        }

        if (connectedMonitors.Count == 0) {
            throw new InvalidOperationException("No connected monitors were found.");
        }

        return request.MonitorTarget switch {
            WindowMonitorTargetKind.TopLeft or
                WindowMonitorTargetKind.TopRight or
                WindowMonitorTargetKind.BottomLeft or
                WindowMonitorTargetKind.BottomRight => ResolveCornerMonitor(connectedMonitors, request.MonitorTarget),
            _ => ResolveCurrentMonitor(window)
        };
    }

    internal static Monitor ResolveCornerMonitor(IReadOnlyList<Monitor> monitors, WindowMonitorTargetKind target) {
        if (monitors.Count == 0) {
            throw new InvalidOperationException("No connected monitors were found.");
        }

        var rows = GroupMonitorRows(monitors);
        bool top = target is WindowMonitorTargetKind.TopLeft or WindowMonitorTargetKind.TopRight;
        // Rows are sorted by their top edge. A staggered row can start higher but extend farther down.
        var rowsFromEdge = top ? rows : rows.OrderByDescending(group => group.Max(m => m.PositionBottom)).ToArray();
        bool left = target is WindowMonitorTargetKind.TopLeft or WindowMonitorTargetKind.BottomLeft;
        var row = MonitorTopologySnapshot.SelectCornerRow(rowsFromEdge, left);

        // A tall display can bridge two stacked rows. At the top, use the display
        // that ends first as the reference. At the bottom, use the one starting last.
        var reference = top ? row.OrderBy(m => m.PositionBottom).First() : row.OrderByDescending(m => m.PositionTop).First();
        var edge = row.Where(m => m == reference || MonitorTopologySnapshot.VerticallyOverlaps(m, reference));
        return target switch {
            WindowMonitorTargetKind.TopLeft or WindowMonitorTargetKind.BottomLeft =>
                edge.First(),
            WindowMonitorTargetKind.TopRight or WindowMonitorTargetKind.BottomRight =>
                edge.OrderByDescending(monitor => monitor.PositionRight).First(),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported corner monitor target.")
        };
    }

    internal static IReadOnlyList<IReadOnlyList<Monitor>> GroupMonitorRows(IReadOnlyList<Monitor> monitors) {
        return MonitorTopologySnapshot.GroupRows(monitors);
    }

    internal static RECT GetPlacementBounds(Monitor monitor) {
        if (monitor == null) {
            throw new ArgumentNullException(nameof(monitor));
        }

        return monitor.GetMonitorWorkArea();
    }

    private Monitor ResolveCurrentMonitor(WindowInfo window) {
        List<Monitor> monitors = _monitors.GetMonitors(connectedOnly: true, refresh: true);
        return WindowMonitorResolver.Resolve(window, monitors) ?? throw new InvalidOperationException("No connected monitors were found.");
    }

    private void ApplyPlacement(WindowInfo window, Monitor? monitor, WindowPlacementRequest request, List<WindowPlacementSnapshot> snapshots, int attempt) {
        WindowPlacementKind placement = request.Placement;
        if (placement == WindowPlacementKind.Restore) {
            _windowManager.RestoreWindow(window);
            WaitForRestoredWindow(window.Handle, request);
            AddSnapshot(snapshots, $"attempt-{attempt}-after-restore", RefreshWindow(window.Handle, request));
            return;
        }

        if (placement == WindowPlacementKind.Maximize) {
            _windowManager.RestoreWindow(window);
            WaitForRestoredWindow(window.Handle, request);
            AddSnapshot(snapshots, $"attempt-{attempt}-after-restore", RefreshWindow(window.Handle, request));

            if (monitor != null) {
                WindowInfo restoredWindow = RefreshWindow(window.Handle, request);
                RECT placementBounds = GetPlacementBounds(monitor);
                _windowManager.SetWindowPosition(
                    restoredWindow,
                    placementBounds.Left,
                    placementBounds.Top,
                    placementBounds.Right - placementBounds.Left,
                    placementBounds.Bottom - placementBounds.Top);
                AddSnapshot(snapshots, $"attempt-{attempt}-after-move", RefreshWindow(window.Handle, request));
            }

            WindowInfo moved = RefreshWindow(window.Handle, request);
            _windowManager.MaximizeWindow(moved);
            AddSnapshot(snapshots, $"attempt-{attempt}-after-maximize", RefreshWindow(window.Handle, request));
            return;
        }

        Monitor targetMonitor = monitor ?? ResolveCurrentMonitor(window);
        RECT target = GetHalfRectangle(placement, GetPlacementBounds(targetMonitor));

        _windowManager.RestoreWindow(window);
        WaitForRestoredWindow(window.Handle, request);
        AddSnapshot(snapshots, $"attempt-{attempt}-after-restore", RefreshWindow(window.Handle, request));

        WindowInfo restored = RefreshWindow(window.Handle, request);
        // The visible frame fills the half; the invisible resize border would otherwise leave a gap at the edges.
        _windowManager.PlaceVisibleFrame(restored, target, WindowManager.GetBounds(targetMonitor), $"Place the window in the {placement}");
        AddSnapshot(snapshots, $"attempt-{attempt}-after-move", RefreshWindow(window.Handle, request));
    }

    private static RECT GetHalfRectangle(WindowPlacementKind placement, RECT area) {
        return placement switch {
            WindowPlacementKind.LeftHalf => WindowManager.GetSnapRectangle(area, SnapPosition.Left),
            WindowPlacementKind.RightHalf => WindowManager.GetSnapRectangle(area, SnapPosition.Right),
            _ => throw new InvalidOperationException($"Unsupported window placement '{placement}'.")
        };
    }

    private bool VerifyPlacement(IntPtr handle, WindowPlacementRequest request, Monitor? monitor) {
        return WaitForWindow(handle, current => IsExpectedPlacement(current, request, monitor, WindowManager.GetVisibleBounds(handle), WindowManager.IsPerMonitorDpiAware(handle)), request);
    }

    internal static bool IsExpectedPlacement(WindowInfo window, WindowPlacementRequest request, Monitor? monitor, RECT? visibleFrame = null, bool perMonitorAware = true) {
        if (request.Placement == WindowPlacementKind.ExactRectangle) {
            return IsNear(window.Left, request.ExactLeft!.Value, request.GeometryTolerancePixels) &&
                IsNear(window.Top, request.ExactTop!.Value, request.GeometryTolerancePixels) &&
                IsNear(window.Width, request.ExactWidth!.Value, request.GeometryTolerancePixels) &&
                IsNear(window.Height, request.ExactHeight!.Value, request.GeometryTolerancePixels);
        }

        if (request.Placement == WindowPlacementKind.Maximize) {
            bool expectedMonitor = monitor == null || window.MonitorIndex == monitor.Index;
            return expectedMonitor && window.State == WindowState.Maximize;
        }

        if (request.Placement == WindowPlacementKind.Restore) {
            return window.State == WindowState.Normal;
        }

        if (monitor == null) {
            return true;
        }

        // Half placement targets the visible frame; exact rectangles above still target the outer window.
        RECT expected = GetHalfRectangle(request.Placement, GetPlacementBounds(monitor));
        RECT outer = new RECT { Left = window.Left, Top = window.Top, Right = window.Left + window.Width, Bottom = window.Top + window.Height };
        RECT actual = visibleFrame ?? outer;
        if (!perMonitorAware && visibleFrame.HasValue) {
            RECT placed = WindowManager.GetFramePlacement(expected, outer, actual, WindowManager.GetBounds(monitor), perMonitorAware);
            expected = new RECT {
                Left = placed.Left + actual.Left - outer.Left,
                Top = placed.Top + actual.Top - outer.Top,
                Right = placed.Right - (outer.Right - actual.Right),
                Bottom = placed.Bottom - (outer.Bottom - actual.Bottom)
            };
        }
        return window.MonitorIndex == monitor.Index &&
            IsNear(actual.Left, expected.Left, request.GeometryTolerancePixels) &&
            IsNear(actual.Top, expected.Top, request.GeometryTolerancePixels) &&
            IsNear(actual.Right - actual.Left, expected.Right - expected.Left, request.GeometryTolerancePixels) &&
            IsNear(actual.Bottom - actual.Top, expected.Bottom - expected.Top, request.GeometryTolerancePixels);
    }

    private bool WaitForWindow(IntPtr handle, Func<WindowInfo, bool> predicate, WindowPlacementRequest request) {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(request.VerificationTimeoutMilliseconds);
        do {
            WindowInfo current = RefreshWindow(handle, request);
            if (predicate(current)) {
                return true;
            }

            Thread.Sleep(request.VerificationIntervalMilliseconds);
        } while (DateTime.UtcNow < deadline);

        return predicate(RefreshWindow(handle, request));
    }

    private bool WaitForRestoredWindow(IntPtr handle, WindowPlacementRequest? request) {
        WindowPlacementRequest waitRequest = request ?? new WindowPlacementRequest {
            VerifyAfterAction = false
        };

        return WaitForWindow(
            handle,
            current => current.State == WindowState.Normal &&
                current.Width > 200 &&
                current.Height > 100,
            waitRequest);
    }

    private static bool IsNear(int actual, int expected, int tolerance) {
        return Math.Abs(actual - expected) <= tolerance;
    }

    private static void AddSnapshot(List<WindowPlacementSnapshot> snapshots, string stage, WindowInfo window) {
        snapshots.Add(WindowPlacementSnapshot.FromWindow(stage, window));
    }
}
