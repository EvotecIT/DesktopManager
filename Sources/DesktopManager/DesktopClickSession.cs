using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Versioning;

namespace DesktopManager;

/// <summary>Observes full windows and checks physical screenshot points against up to eight recent observations.</summary>
[SupportedOSPlatform("windows")]
public sealed class DesktopClickSession {
    private readonly Queue<ClickBaseline> _history = new();
    private readonly DesktopAutomationService _automation = new();

    private readonly Func<string, bool>? _allowProcess;

    /// <summary>Creates an isolated observation history.</summary>
    public DesktopClickSession() { }

    internal DesktopClickSession(Func<string, bool> allowProcess) {
        _allowProcess = allowProcess;
    }

    /// <summary>Captures exactly one window without desktop fallback. Observations expire after 30 seconds.</summary>
    public WindowClickObservation Observe(WindowQueryOptions query) {
        WindowClickObservation observation = CaptureObservation(query);
        Remember(observation.Baseline);
        return observation;
    }

    // File-backed callers commit to the bounded history only after their output succeeds.
    internal WindowClickObservation CaptureObservation(WindowQueryOptions query) {
        return WindowDpiContext.Execute(() => {
            var windows = _automation.GetWindows(query);
            if (windows.Count != 1) {
                throw new InvalidOperationException("Select exactly one window to observe.");
            }
            IntPtr handle = windows[0].Handle;
            ClickBaseline baseline = GuardedPointer.Describe(handle, DesktopSessionService.GetLastInputTick());
            if (_allowProcess != null && !_allowProcess(baseline.ProcessName)) {
                throw new InvalidOperationException("The selected process is outside the observation policy.");
            }
            DesktopCapture capture = _automation.CaptureWindow(handle, new WindowCaptureOptions());
            if (capture.IsDarkCapture != false || capture.CapturedScreenBounds != baseline.Bounds ||
                baseline.CompareWindow(GuardedPointer.Describe(handle, baseline.LastInputTick)) != null) {
                throw new InvalidOperationException("The capture is dark or the window changed. Observe the window again.");
            }
            baseline.Record(capture.Frame);
            return new WindowClickObservation(capture, baseline);
        });
    }

    internal void Remember(ClickBaseline baseline) {
        if (!baseline.IsValid) {
            throw new ArgumentException("Invalid window observation.", nameof(baseline));
        }
        lock (_history) {
            if (_history.Count == 8) {
                _history.Dequeue();
            }
            _history.Enqueue(baseline);
        }
    }

    /// <summary>Checks an outer-window screenshot point. Foreground mode permits one physical click without activation or retry.</summary>
    public WindowClickResult Click(WindowQueryOptions query, string observationId, int x, int y,
        DesktopInteractionMode mode = DesktopInteractionMode.Preview, MouseButton button = MouseButton.Left) {
        var result = new WindowClickResult();
        var timer = Stopwatch.StartNew();
        try {
            if (mode == DesktopInteractionMode.Background) {
                return result.Reject("foreground-required", "unsupported");
            }
            if ((mode != DesktopInteractionMode.Preview && mode != DesktopInteractionMode.Foreground) ||
                (button != MouseButton.Left && button != MouseButton.Right)) {
                return result.Reject("invalid-request");
            }
            ClickBaseline? baseline;
            lock (_history) {
                baseline = _history.FirstOrDefault(b => b.Id == observationId);
            }
            if (baseline == null) {
                return result.Reject("observation-unknown");
            }
            if (baseline.IsExpired(DateTime.UtcNow)) {
                return result.Reject("observation-expired");
            }
            if (_allowProcess != null && !_allowProcess(baseline.ProcessName)) {
                return result.Reject("process-blocked");
            }
            if (x < 0 || y < 0 || x >= baseline.Bounds.Width || y >= baseline.Bounds.Height) {
                return result.Reject("outside-window");
            }
            return WindowDpiContext.Execute(() => Execute(query, baseline, x, y, mode, button, result, timer));
        } catch (NativeOperationOutcomeUnknownException) {
            return result.Reject("native-outcome-unknown", "outcome-unknown");
        } catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException ||
            ex is ArgumentException || ex is NotSupportedException || ex is OverflowException) {
            return result.PointerPositioned ? result.Reject("dispatch-uncertain", "outcome-unknown") : result.Reject("window-unavailable");
        } finally {
            result.ValidationMilliseconds = timer.ElapsedMilliseconds - result.DispatchMilliseconds;
        }
    }

    private WindowClickResult Execute(WindowQueryOptions query, ClickBaseline baseline, int x, int y,
        DesktopInteractionMode mode, MouseButton button, WindowClickResult result, Stopwatch timer) {
        uint input = 0;
        if (mode == DesktopInteractionMode.Foreground && !ForegroundInteraction.TryStart(out input)) {
            result.InterruptionReason = "input-unavailable";
            return result.Reject("input-unavailable", "interrupted");
        }
        if (mode == DesktopInteractionMode.Foreground && baseline.LastInputTick != input) {
            result.InterruptionReason = "user-input";
            return result.Reject("user-input", "interrupted");
        }
        IntPtr handle = new(baseline.Handle);
        using var lease = DesktopInteractionLease.TryAcquire(handle, mode);
        if (lease == null) {
            return result.Reject("interaction-busy");
        }
        if (query.Handle.HasValue && query.Handle.Value != handle) {
            return result.Reject("window-changed");
        }
        if (!_automation.GetWindows(query).Any(w => w.Handle == handle && w.ProcessId == baseline.ProcessId)) {
            return result.Reject("window-changed");
        }
        string? mismatch = baseline.CompareWindow(GuardedPointer.Describe(handle, baseline.LastInputTick));
        if (mismatch != null) {
            return result.Reject(mismatch);
        }
        int screenX = checked(baseline.Bounds.Left + x);
        int screenY = checked(baseline.Bounds.Top + y);
        result.ScreenX = screenX;
        result.ScreenY = screenY;

        DesktopCapture capture = _automation.CaptureWindow(handle, new WindowCaptureOptions());
        if (capture.IsDarkCapture != false || capture.CapturedScreenBounds != baseline.Bounds ||
            !baseline.Matches(capture.Frame, x, y)) {
            return result.Reject("target-changed");
        }
        mismatch = baseline.CompareWindow(GuardedPointer.Describe(handle, baseline.LastInputTick));
        if (mismatch != null) {
            return result.Reject(mismatch);
        }
        if (!GuardedPointer.HitsWindow(handle, screenX, screenY)) {
            return result.Reject("target-obscured");
        }
        if (baseline.IsExpired(DateTime.UtcNow)) {
            return result.Reject("observation-expired");
        }
        if (mode == DesktopInteractionMode.Preview) {
            result.Outcome = "preview";
            return result;
        }
        if (MonitorNativeMethods.GetForegroundWindow() != handle) {
            result.InterruptionReason = "foreground-required";
            return result.Reject("foreground-required");
        }
        long started = timer.ElapsedMilliseconds;
        try {
            return GuardedPointer.Dispatch(handle, screenX, screenY, button, input, result);
        } finally {
            result.DispatchMilliseconds = timer.ElapsedMilliseconds - started;
        }
    }
}
