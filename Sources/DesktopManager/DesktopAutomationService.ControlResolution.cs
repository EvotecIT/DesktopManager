using System;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
    private WindowControlInfo? ResolveExactControl(WindowInfo window, DesktopControlSelector selector, Func<int>? remaining = null) {
        if (!selector.IsValid || window.Handle != selector.WindowHandle) {
            return null;
        }
        IntPtr handle = selector.ControlHandle;
        if (handle != IntPtr.Zero) {
            if (handle == window.Handle || MonitorNativeMethods.GetAncestor(handle, MonitorNativeMethods.GA_ROOT) != window.Handle) {
                return null;
            }
            WindowControlInfo native = new ControlEnumerator().GetControlMetadata(window.Handle, handle);
            return IsNativeObservationTargetCurrent(window, native) ? native : null;
        }
        var control = new UiAutomationControlService().ResolveActionId(window, selector.AutomationId!,
            remaining?.Invoke() ?? UiAutomationStaDispatcher.DefaultInvocationTimeoutMilliseconds);
        if (control == null) {
            return null;
        }
        if (control.Handle != IntPtr.Zero) {
            // UI Automation supplies a native handle but no dialog ID. Pin the native
            // metadata used by the Win32 provider without relaxing password checks.
            var native = ResolveExactControl(window, new DesktopControlSelector(window.Handle, control.Handle), remaining);
            if (native == null || native.IsPassword != control.IsPassword) {
                return null;
            }
            native.ActionProcessId = control.ActionProcessId;
            native.AutomationId = control.AutomationId;
            native.RuntimeId = control.RuntimeId;
            return native;
        }
        return IsPinnedControlCurrent(window, control) ? control : null;
    }

    private static bool ActionControlIsEnabled(WindowControlInfo control) =>
        control.Handle == IntPtr.Zero ? control.IsEnabled == true : MonitorNativeMethods.IsWindowEnabled(control.Handle);

    private static bool IsPinnedControlCurrent(WindowInfo window, WindowControlInfo control, Func<int>? remaining = null) {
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

    private DesktopControlObservation? ReadPinnedControl(WindowInfo window, WindowControlInfo control, Func<int>? remaining) {
        if (!IsPinnedControlCurrent(window, control, remaining)) {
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
}
