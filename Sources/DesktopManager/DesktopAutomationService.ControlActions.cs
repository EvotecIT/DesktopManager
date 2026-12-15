using System;
using System.ComponentModel;
using System.Diagnostics;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
    /// <summary>Previews or dispatches one control action and verifies the requested state on a pinned control.</summary>
    /// <remarks>A result already present before dispatch is reported separately. An uncertain dispatch is never retried. Observation and dispatch are separate operations. Use application-side synchronization when exactly-once execution is required.</remarks>
    public DesktopControlActionResult PerformControlAction(DesktopControlActionRequest request) =>
        PerformControlAction(request, null);

    internal DesktopControlActionResult PerformControlAction(DesktopControlActionRequest request, Func<string, bool>? allowProcess) {
        if (request == null) {
            throw new ArgumentNullException(nameof(request));
        }
        request = request.Snapshot();
        var result = new DesktopControlActionResult();
        string? failure = request.Validate();
        if (failure != null) {
            return result.Finish("rejected", failure);
        }

        var clock = Stopwatch.StartNew();
        bool dispatching = false;
        bool dispatchStarted = false;
        try {
            uint input = request.Mode == DesktopInteractionMode.Foreground ? DesktopSessionService.GetLastInputTick() : 0;
            WindowInfo? window = GetWindow(request.WindowHandle, includeHidden: false, includeCloaked: false);
            if (window == null || !MonitorNativeMethods.IsWindowEnabled(window.Handle)) {
                return result.Finish("rejected", "window-unavailable");
            }
            using var process = Process.GetProcessById(checked((int)window.ProcessId));
            if (allowProcess != null && !allowProcess(process.ProcessName)) {
                return result.Finish("rejected", "process-blocked");
            }
            WindowControlInfo? target = ResolveExactControl(window, new DesktopControlSelector(window.Handle, request.ControlHandle, request.AutomationId));
            if (target == null || !ActionControlIsEnabled(target)) {
                return result.Finish("rejected", "target-unavailable");
            }
            WindowControlInfo? expected = request.ResultHandle == IntPtr.Zero && request.ResultAutomationId == null
                ? target : ResolveExactControl(window, new DesktopControlSelector(window.Handle, request.ResultHandle, request.ResultAutomationId));
            if (expected == null) {
                return result.Finish("rejected", "result-unavailable");
            }
            if (request.Action != DesktopControlAction.Invoke && target.IsPassword != false) {
                return result.Finish("rejected", "restricted-target");
            }

            result.SupportsBackground = request.Action switch {
                DesktopControlAction.Invoke => target.SupportsBackgroundClick,
                DesktopControlAction.SetText => target.SupportsBackgroundText,
                DesktopControlAction.SendKeys => target.SupportsBackgroundKeys,
                _ => false
            };
            // Only direct operations are eligible. A focused keyboard fallback cannot
            // guarantee that every character reaches the pinned element.
            if (!result.SupportsBackground) {
                return result.Finish("unsupported", "direct-action-required");
            }

            if (target.Handle == IntPtr.Zero && !ReferenceEquals(target, expected) &&
                ReadPinnedControl(window, target, null)?.IsEnabled != true) {
                return result.Finish("rejected", "target-changed");
            }
            DesktopControlObservation? before = ReadPinnedControl(window, expected, null);
            if (before == null || !request.CanVerify(before) || (ReferenceEquals(target, expected) && before.IsEnabled != true)) {
                return result.Finish("rejected", "result-unreadable");
            }
            result.MatchedBefore = request.Matches(before);
            if (request.Mode == DesktopInteractionMode.Preview) {
                return result.Finish("preview");
            }
            if (result.MatchedBefore) {
                return result.Finish("rejected", "expected-state-already-present");
            }
            if (request.Mode == DesktopInteractionMode.Foreground && MonitorNativeMethods.GetForegroundWindow() != window.Handle) {
                return result.Finish("interrupted", "foreground-required");
            }
            if (process.HasExited || !IsPinnedControlCurrent(window, target) || !IsPinnedControlCurrent(window, expected) ||
                !ActionControlIsEnabled(target)) {
                return result.Finish("rejected", "target-changed");
            }
            if (request.Mode == DesktopInteractionMode.Foreground && !GuardedPointer.IsIdle(window.Handle, input)) {
                return result.Finish("interrupted", "user-input");
            }
            result.ValidationMilliseconds = clock.ElapsedMilliseconds;
            clock.Restart();
            dispatchStarted = true;
            dispatching = true;
            try {
                DispatchControlAction(window, target, request, result, () => {
                    // Providers can spend time resolving patterns or reading edit preconditions.
                    // Check the pinned result again after that preparation, before the first write.
                    var latest = ReadPinnedControl(window, expected, null);
                    if (latest == null || !request.CanVerify(latest)) {
                        throw new ControlActionRefusal("result-unreadable");
                    }
                    if (request.Matches(latest)) {
                        throw new ControlActionRefusal("expected-state-already-present");
                    }
                    if (process.HasExited || !MonitorNativeMethods.IsWindowEnabled(window.Handle) ||
                        !ActionControlIsEnabled(target) ||
                        (target.Handle != IntPtr.Zero && !IsNativeObservationTargetCurrent(window, target))) {
                        throw new ControlActionRefusal("target-changed");
                    }
                    if (request.Mode == DesktopInteractionMode.Foreground) {
                        if (MonitorNativeMethods.GetForegroundWindow() != window.Handle) {
                            throw new ControlActionRefusal("foreground-required", interrupted: true);
                        }
                        if (!GuardedPointer.IsIdle(window.Handle, input)) {
                            throw new ControlActionRefusal("user-input", interrupted: true);
                        }
                    }
                });
            } finally {
                result.DispatchMilliseconds = clock.ElapsedMilliseconds;
            }
            dispatching = false;
            if (result.Applied != true) {
                return result;
            }

            clock.Restart();
            try {
                return VerifyControlAction(window, process, expected, request, result, clock);
            } finally {
                result.VerificationMilliseconds = clock.ElapsedMilliseconds;
            }
        } catch (ControlActionRefusal refusal) {
            result.MatchedBefore = refusal.Message == "expected-state-already-present";
            return result.Finish(refusal.Interrupted ? "interrupted" : "rejected", refusal.Message);
        } catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or
            TimeoutException or NotSupportedException or System.Reflection.TargetInvocationException or System.Runtime.InteropServices.COMException) {
            if (dispatching) {
                return result.Finish("outcome-unknown", "dispatch-uncertain");
            }
            return result.Applied == true ? result.Finish("verification-failed", "observation-unavailable")
                : result.Finish("rejected", "target-unavailable");
        } finally {
            if (!dispatchStarted) {
                result.ValidationMilliseconds = clock.ElapsedMilliseconds;
            }
        }
    }

    private sealed class ControlActionRefusal : InvalidOperationException {
        internal ControlActionRefusal(string reason, bool interrupted = false) : base(reason) {
            Interrupted = interrupted;
        }

        internal bool Interrupted { get; }
    }

    private void DispatchControlAction(WindowInfo window, WindowControlInfo target,
        DesktopControlActionRequest request, DesktopControlActionResult result, Action beforeDispatch) {
        switch (request.Action) {
            case DesktopControlAction.Invoke:
                if (target.Handle == IntPtr.Zero) {
                    var provider = new UiAutomationControlService();
                    if (!provider.TryInvoke(window, target, beforeDispatch)) {
                        result.Finish(provider.LastOperationTimedOut ? "outcome-unknown" : "rejected",
                            provider.LastOperationTimedOut ? "dispatch-uncertain" : "invoke-unavailable");
                        return;
                    }
                } else {
                    beforeDispatch();
                    ClickControl(window, target, MouseButton.Left);
                }
                break;
            case DesktopControlAction.SetText:
                var edit = new DesktopTextEditRequest {
                    Text = request.Text!, Mode = DesktopTextEditMode.ReplaceDocument,
                    AllowForegroundInputFallback = false, VerifyAfterEdit = false
                };
                DesktopTextEditResult change = EditResolvedControlText(window, target, edit,
                    CreateTextEditObservationOptions(new DesktopControlObservationOptions {
                        UseUiAutomation = target.Handle == IntPtr.Zero,
                        IncludeNativeFallback = target.Handle != IntPtr.Zero,
                        MaxTextLength = DesktopTextObservationOptions.MaximumTextLength
                    }, edit.Text.Length), null, allowNativeReplacementFallback: false, beforeDispatch: beforeDispatch);
                if (!change.Success) {
                    result.Finish(change.FailureCode == "mutation-outcome-unknown" ? "outcome-unknown" : "rejected", change.FailureCode);
                    return;
                }
                break;
            case DesktopControlAction.SendKeys:
                beforeDispatch();
                SendControlKeys(window, target, request.Keys!, ensureForegroundWindow: false, allowForegroundInputFallback: false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }
        result.Applied = true;
    }
}
