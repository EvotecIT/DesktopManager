using System;
using System.Diagnostics;
using System.Threading;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
    private WindowControlInfo? ResolveActionControl(WindowInfo window, IntPtr handle, string? automationId) {
        if (handle != IntPtr.Zero) {
            if (handle == window.Handle || MonitorNativeMethods.GetAncestor(handle, MonitorNativeMethods.GA_ROOT) != window.Handle) {
                return null;
            }
            WindowControlInfo native = new ControlEnumerator().GetControlMetadata(window.Handle, handle);
            return IsNativeObservationTargetCurrent(window, native) ? native : null;
        }
        var control = new UiAutomationControlService().ResolveActionId(window, automationId!,
            UiAutomationStaDispatcher.DefaultInvocationTimeoutMilliseconds);
        if (control == null) {
            return null;
        }
        if (control.Handle != IntPtr.Zero) {
            // UI Automation supplies a native handle but no dialog ID. Pin the native
            // metadata used by the Win32 provider without relaxing password checks.
            var native = ResolveActionControl(window, control.Handle, null);
            if (native == null || native.IsPassword != control.IsPassword) {
                return null;
            }
            native.ActionProcessId = control.ActionProcessId;
            native.AutomationId = control.AutomationId;
            native.RuntimeId = control.RuntimeId;
            return native;
        }
        return ActionControlCurrent(window, control) ? control : null;
    }

    private static bool ActionControlIsEnabled(WindowControlInfo control) =>
        control.Handle == IntPtr.Zero ? control.IsEnabled == true : MonitorNativeMethods.IsWindowEnabled(control.Handle);

    private static bool ActionControlCurrent(WindowInfo window, WindowControlInfo control, Func<int>? remaining = null) {
        if (control.Handle == IntPtr.Zero) {
            MonitorNativeMethods.GetWindowThreadProcessId(window.Handle, out uint pid);
            return pid == window.ProcessId && control.ActionProcessId == pid && control.Source == WindowControlSource.UiAutomation && !string.IsNullOrEmpty(control.RuntimeId);
        }
        if (control.Handle == window.Handle || !IsNativeObservationTargetCurrent(window, control)) {
            return false;
        }
        if (control.ActionProcessId.HasValue) {
            var resolved = new UiAutomationControlService().ResolveActionId(window, control.AutomationId,
                remaining?.Invoke() ?? UiAutomationStaDispatcher.DefaultInvocationTimeoutMilliseconds);
            if (!UiAutomationControlService.MatchesActionIdentity(control, resolved)) {
                return false;
            }
        }
        var current = new ControlEnumerator().GetControlMetadata(window.Handle, control.Handle);
        return current.ClassName == control.ClassName && current.Id == control.Id &&
            !string.IsNullOrEmpty(current.ClassName) && current.IsPassword == control.IsPassword;
    }

    private DesktopControlObservation? ReadActionState(WindowInfo window, WindowControlInfo control, Func<int>? remaining) {
        if (!ActionControlCurrent(window, control, remaining)) {
            return null;
        }
        int budget = remaining?.Invoke() ?? UiAutomationStaDispatcher.DefaultInvocationTimeoutMilliseconds;
        if (budget <= 0) {
            return null;
        }
        bool uia = control.Handle == IntPtr.Zero;
        var options = new DesktopControlObservationOptions { UseUiAutomation = uia, IncludeNativeFallback = !uia };
        // Bypass the observation API's cached enabled-state and metadata fallbacks.
        var state = uia
            ? new UiAutomationControlService().TryObserveControl(window, control, options, budget)
            : ObserveResolvedControl(window, control, options, budget, remaining);
        if (state == null || state.Identity.WindowHandle != window.Handle ||
            (uia ? state.Source != "uia" || state.Identity.RuntimeId != control.RuntimeId : state.Identity.ControlHandle != control.Handle)) {
            return null;
        }
        return state;
    }

    private DesktopControlActionResult VerifyControlAction(WindowInfo window, Process process, WindowControlInfo expected,
        DesktopControlActionRequest request, DesktopControlActionResult result, Stopwatch clock) {
        using var signal = new AutoResetEvent(false);
        Func<int> remaining = () => GetRemainingProviderTimeout(clock, request.TimeoutMilliseconds);
        IDisposable? subscription = null;
        // Providers may read text and state separately. Require consecutive matching
        // samples for a compound expectation, never an atomicity guarantee.
        int required = (request.ExpectedText != null ? 1 : 0) + (request.ExpectedEnabled.HasValue ? 1 : 0) +
            (request.ExpectedChecked.HasValue ? 1 : 0);
        bool previousMatch = false;
        try {
            while (remaining() > 0) {
                if (process.HasExited || (expected.Handle != IntPtr.Zero && !IsNativeObservationTargetCurrent(window, expected))) {
                    return result.Finish("verification-failed", "result-changed");
                }
                var state = ReadActionState(window, expected, remaining);
                bool matches = state != null && request.Matches(state);
                if (matches && (required == 1 || previousMatch) && remaining() > 0 && !process.HasExited) {
                    result.VerificationSource = state!.Source;
                    return result.Finish("verified");
                }
                previousMatch = matches;
                if (expected.Handle == IntPtr.Zero && subscription == null) {
                    subscription = TryCreateAutomationChangeSubscription(CreatePinnedWindowQuery(window), signal, remaining);
                }
                if (remaining() > 0) {
                    UiAutomationControlService.WaitForSignalWithCurrentUiMessagePump(signal,
                        GetRemainingWaitInterval(clock, request.TimeoutMilliseconds, 100));
                }
            }
        } finally {
            DisposeAutomationChangeSubscription(subscription, remaining);
        }
        return result.Finish("verification-failed", "timeout");
    }
}
