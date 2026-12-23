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
        Monitor? targetMonitor = null;
        bool verified = true;
        int maxAttempts = Math.Max(1, request.MaxAttempts);
        for (int attempt = 1; attempt <= maxAttempts; attempt++) {
            window = RefreshWindow(resolvedHandle, request);
            AddSnapshot(snapshots, $"attempt-{attempt}-before", window);
            // A retry must not step to another monitor after the first attempt already moved the window.
            if (RequiresTargetMonitor(request.Placement) && (targetMonitor == null || !IsRelativeTarget(request))) {
                targetMonitor = ResolveTargetMonitor(request, window);
            }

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

    private static bool IsRelativeTarget(WindowPlacementRequest request) {
        return !request.MonitorIndex.HasValue &&
            request.MonitorTarget is WindowMonitorTargetKind.Next or WindowMonitorTargetKind.Previous;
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

        if (IsRelativeTarget(request)) {
            return ResolveAdjacentMonitor(connectedMonitors, ResolveCurrentMonitor(window), request.MonitorTarget,
                SkippedIndexes(connectedMonitors, request.SkippedMonitorKeys));
        }

        return request.MonitorTarget switch {
            WindowMonitorTargetKind.TopLeft or
                WindowMonitorTargetKind.TopRight or
                WindowMonitorTargetKind.BottomLeft or
                WindowMonitorTargetKind.BottomRight => ResolveCornerMonitor(connectedMonitors, request.MonitorTarget),
            _ => ResolveCurrentMonitor(window)
        };
    }

    // Indexes can change with every enumeration, so the stable keys are resolved in the list that is searched.
    private static int[]? SkippedIndexes(IReadOnlyList<Monitor> monitors, IReadOnlyCollection<string>? stableKeys) =>
        stableKeys == null || stableKeys.Count == 0 ? null : monitors
            .Where(monitor => stableKeys.Contains(MonitorIdentity.FromMonitor(monitor).StableKey, StringComparer.OrdinalIgnoreCase))
            .Select(monitor => monitor.Index).ToArray();

    internal static Monitor ResolveCornerMonitor(IReadOnlyList<Monitor> monitors, WindowMonitorTargetKind target) {
        if (monitors.Count == 0) {
            throw new InvalidOperationException("No connected monitors were found.");
        }

        (bool top, bool left) = target switch {
            WindowMonitorTargetKind.TopLeft => (true, true),
            WindowMonitorTargetKind.TopRight => (true, false),
            WindowMonitorTargetKind.BottomLeft => (false, true),
            WindowMonitorTargetKind.BottomRight => (false, false),
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported corner monitor target.")
        };
        return MonitorTopologySnapshot.SelectCornerMonitor(GroupMonitorRows(monitors), top, left);
    }

    internal static Monitor ResolveAdjacentMonitor(IReadOnlyList<Monitor> monitors, Monitor current, WindowMonitorTargetKind target,
        IReadOnlyCollection<int>? skipped = null) {
        List<Monitor> ordered = GroupMonitorRows(monitors).SelectMany(row => row).ToList();
        int position = ordered.FindIndex(monitor => monitor.Index == current.Index);
        if (position < 0) {
            throw new InvalidOperationException("The window's monitor is not part of the connected layout.");
        }

        int step = target == WindowMonitorTargetKind.Previous ? ordered.Count - 1 : 1;
        for (int moves = 1; moves < ordered.Count; moves++) {
            Monitor candidate = ordered[(position + moves * step) % ordered.Count];
            if (skipped?.Contains(candidate.Index) != true) {
                return candidate;
            }
        }
        return ordered[position];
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
        _windowManager.RestoreWindow(window);
        WaitForRestoredWindow(window.Handle, request);
        AddSnapshot(snapshots, $"attempt-{attempt}-after-restore", RefreshWindow(window.Handle, request));

        WindowInfo restored = RefreshWindow(window.Handle, request);
        RECT area = GetPlacementBounds(targetMonitor);
        RECT target;
        if (placement == WindowPlacementKind.Center) {
            RECT frame = WindowManager.GetVisibleBounds(restored.Handle);
            target = WindowManager.CenterInArea(area, frame.Right - frame.Left, frame.Bottom - frame.Top);
        } else {
            target = GetSnapTarget(placement, area);
        }
        // The visible frame fills the target; the invisible resize border would otherwise leave a gap at the edges.
        _windowManager.PlaceVisibleFrame(restored, target, WindowManager.GetBounds(targetMonitor), $"Place the window in the {placement}");
        AddSnapshot(snapshots, $"attempt-{attempt}-after-move", RefreshWindow(window.Handle, request));
    }

    private static RECT GetSnapTarget(WindowPlacementKind placement, RECT area) {
        return WindowManager.GetSnapRectangle(area, placement switch {
            WindowPlacementKind.LeftHalf => SnapPosition.Left,
            WindowPlacementKind.RightHalf => SnapPosition.Right,
            WindowPlacementKind.TopHalf => SnapPosition.Top,
            WindowPlacementKind.BottomHalf => SnapPosition.Bottom,
            WindowPlacementKind.TopLeft => SnapPosition.TopLeft,
            WindowPlacementKind.TopRight => SnapPosition.TopRight,
            WindowPlacementKind.BottomLeft => SnapPosition.BottomLeft,
            WindowPlacementKind.BottomRight => SnapPosition.BottomRight,
            _ => throw new InvalidOperationException($"Unsupported window placement '{placement}'.")
        });
    }

    private static RECT GetOuterBounds(WindowInfo window) {
        return new RECT { Left = window.Left, Top = window.Top, Right = window.Left + window.Width, Bottom = window.Top + window.Height };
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

        // Snapped placement targets the visible frame; exact rectangles above still target the outer window.
        RECT outer = GetOuterBounds(window);
        RECT actual = visibleFrame ?? outer;
        RECT area = GetPlacementBounds(monitor);
        RECT expected = request.Placement == WindowPlacementKind.Center
            ? WindowManager.CenterInArea(area, actual.Right - actual.Left, actual.Bottom - actual.Top)
            : GetSnapTarget(request.Placement, area);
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
