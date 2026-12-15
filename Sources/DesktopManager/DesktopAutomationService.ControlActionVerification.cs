using System;
using System.Diagnostics;
using System.Threading;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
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
                var state = ReadPinnedControl(window, expected, remaining);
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
