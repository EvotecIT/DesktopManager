using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace DesktopManager;

public sealed partial class DesktopAutomationService {
    /// <summary>Resolves one exact control and reads its current state without sending input or returning text.</summary>
    public DesktopControlUpdate ResolveControl(DesktopControlSelector selector) => ResolveControl(selector, null);

    internal DesktopControlUpdate ResolveControl(DesktopControlSelector selector, Func<string, bool>? allowProcess) =>
        WatchControl(selector, 5000, 100, 1, default, allowProcess, trackLifetime: false).First();

    /// <summary>Yields the initial state, changed fields and one terminal record for a pinned control.</summary>
    /// <remarks>The observation period starts after resolution. Stop enumerating or cancel to end the watch early.
    /// Changes between samples can be missed. The watch never automatically switches to a replacement control.</remarks>
    public IEnumerable<DesktopControlUpdate> WatchControl(DesktopControlSelector selector, int durationMilliseconds = 5000,
        int intervalMilliseconds = 100, int maxChanges = 16, CancellationToken cancellationToken = default) =>
        WatchControl(selector, durationMilliseconds, intervalMilliseconds, maxChanges, cancellationToken, null);

    internal IEnumerable<DesktopControlUpdate> WatchControl(DesktopControlSelector selector, int durationMilliseconds,
        int intervalMilliseconds, int maxChanges, CancellationToken cancellationToken, Func<string, bool>? allowProcess,
        bool trackLifetime = true) {
        if (selector == null) {
            throw new ArgumentNullException(nameof(selector));
        }
        if (durationMilliseconds is < 1 or > 60000) {
            throw new ArgumentOutOfRangeException(nameof(durationMilliseconds));
        }
        if (intervalMilliseconds is < 25 or > 5000) {
            throw new ArgumentOutOfRangeException(nameof(intervalMilliseconds));
        }
        if (maxChanges is < 1 or > 64) {
            throw new ArgumentOutOfRangeException(nameof(maxChanges));
        }
        return ObserveExactControl(selector, durationMilliseconds, intervalMilliseconds, maxChanges, cancellationToken, allowProcess, trackLifetime);
    }

    private IEnumerable<DesktopControlUpdate> ObserveExactControl(DesktopControlSelector selector, int duration,
        int interval, int limit, CancellationToken token, Func<string, bool>? allowProcess, bool trackLifetime) {
        var clock = Stopwatch.StartNew();
        DesktopControlUpdate End(string kind, string reason) => new(kind, clock.ElapsedMilliseconds, reason: reason);
        if (!selector.IsValid || token.IsCancellationRequested) {
            yield return token.IsCancellationRequested ? End("cancelled", "cancelled") : End("unavailable", "invalid-selector");
            yield break;
        }

        using var signal = new AutoResetEvent(false);
        NativeControlLifetime? lifetime = null;
        Process? owner = null;
        WindowInfo? window = null;
        WindowControlInfo? control = null;
        try {
            string? failure = null;
            int InitialBudget() => GetRemainingProviderTimeout(clock, UiAutomationStaDispatcher.DefaultInvocationTimeoutMilliseconds);
            try {
                window = GetWindow(selector.WindowHandle, includeHidden: false, includeCloaked: false);
                if (window == null) {
                    failure = "window-unavailable";
                } else {
                    owner = Process.GetProcessById(checked((int)window.ProcessId));
                    if (allowProcess != null && !allowProcess(owner.ProcessName)) {
                        failure = "process-blocked";
                    } else {
                        // Start before reading native metadata. A reused HWND may have the
                        // same class, dialog ID and owner as its predecessor.
                        if (trackLifetime && selector.ControlHandle != IntPtr.Zero) {
                            lifetime = new NativeControlLifetime(window, selector.ControlHandle, signal);
                        }
                        control = ResolveExactControl(window, selector, InitialBudget);
                        if (trackLifetime && lifetime == null && control != null && control.Handle != IntPtr.Zero) {
                            lifetime = new NativeControlLifetime(window, control.Handle, signal);
                        }
                    }
                }
            } catch (Exception ex) when (IsObservationFailure(ex)) {
                failure = "target-unavailable";
            }
            if (token.IsCancellationRequested) {
                yield return End("cancelled", "cancelled");
                yield break;
            }
            if (owner == null || window == null || control == null || failure != null) {
                yield return End("unavailable", failure ?? "target-unavailable");
                yield break;
            }

            var previous = SamplePinnedControl(window, control, owner, InitialBudget, out string? fingerprint);
            bool synchronized = lifetime == null || lifetime.Synchronize(InitialBudget());
            if (lifetime?.Destroyed == true && !token.IsCancellationRequested) {
                yield return End("unavailable", "target-lost");
                yield break;
            }
            if (token.IsCancellationRequested || previous == null || !synchronized) {
                yield return token.IsCancellationRequested ? End("cancelled", "cancelled") : End("unavailable", "observation-unavailable");
                yield break;
            }
            uint deadline = unchecked((uint)Environment.TickCount + (uint)duration);
            var watch = Stopwatch.StartNew();
            yield return new DesktopControlUpdate("resolved", clock.ElapsedMilliseconds, previous);

            using var registration = token.Register(() => signal.Set());
            int Remaining() => token.IsCancellationRequested ? 0 : GetRemainingProviderTimeout(watch, duration);
            IDisposable? subscription = null;
            try {
                if (control.Handle == IntPtr.Zero && Remaining() > 0) {
                    try {
                        subscription = TryCreateAutomationChangeSubscription(CreatePinnedWindowQuery(window), signal, Remaining);
                    } catch (Exception ex) when (IsObservationFailure(ex)) {
                        // Polling remains available when this provider cannot subscribe to events.
                    }
                }
                while (Remaining() > 0 && limit > 0) {
                    UiAutomationControlService.WaitForSignalWithCurrentUiMessagePump(signal,
                        GetRemainingWaitInterval(watch, duration, interval));
                    if (Remaining() <= 0) {
                        break;
                    }
                    if (lifetime?.Destroyed == true) {
                        break;
                    }
                    var current = SamplePinnedControl(window, control, owner, Remaining, out string? nextFingerprint);
                    if (Remaining() <= 0) {
                        break;
                    }
                    if (current == null || lifetime?.Destroyed == true) {
                        yield return End("unavailable", "target-lost");
                        yield break;
                    }
                    var changes = current.ChangesSince(previous, nextFingerprint != fingerprint);
                    if (changes.Count > 0) {
                        if (lifetime != null) {
                            bool caughtUp = lifetime.Synchronize(Remaining());
                            if (token.IsCancellationRequested || lifetime.Destroyed) {
                                break;
                            }
                            if (!caughtUp) {
                                yield return End("unavailable", "observation-unavailable");
                                yield break;
                            }
                            if (Remaining() <= 0) {
                                break;
                            }
                        }
                        previous = current;
                        fingerprint = nextFingerprint;
                        limit--;
                        yield return new DesktopControlUpdate("changed", clock.ElapsedMilliseconds, current, changes);
                    }
                }
            } finally {
                DisposeAutomationChangeSubscription(subscription, Remaining);
            }
            // A slow consumer, provider or hook thread may run past the deadline.
            // Drain queued notifications before declaring a normal duration expiry.
            bool drained = token.IsCancellationRequested || limit == 0 || lifetime == null ||
                lifetime.Destroyed || lifetime.Synchronize();
            if (token.IsCancellationRequested) {
                yield return End("cancelled", "cancelled");
            } else if (limit > 0 && lifetime?.DestroyedBefore(deadline) == true) {
                yield return End("unavailable", "target-lost");
            } else if (!drained) {
                yield return End("unavailable", "observation-unavailable");
            } else {
                yield return End("completed", limit == 0 ? "change-limit" : "duration");
            }
        } finally {
            owner?.Dispose();
            lifetime?.Dispose();
        }
    }

    private DesktopControlSnapshot? SamplePinnedControl(WindowInfo window, WindowControlInfo control, Process owner,
        Func<int> remaining, out string? fingerprint) {
        fingerprint = null;
        try {
            if (owner.HasExited || remaining() <= 0) {
                return null;
            }
            var observation = ReadPinnedControl(window, control, remaining);
            if (observation == null || remaining() <= 0 || owner.HasExited ||
                (observation.Source != "win32" && observation.Source != "uia") ||
                (control.Handle != IntPtr.Zero && !IsNativeObservationTargetCurrent(window, control))) {
                return null;
            }
            var sample = new DesktopControlSnapshot(observation, control);
            fingerprint = sample.CanCompareText ? observation.Text.ContentFingerprint : null;
            return sample;
        } catch (Exception ex) when (IsObservationFailure(ex)) {
            return null;
        }
    }

    private static bool IsObservationFailure(Exception ex) =>
        ex is Win32Exception or InvalidOperationException or ArgumentException or TimeoutException or NotSupportedException or
            System.Reflection.TargetInvocationException or System.Runtime.InteropServices.COMException;
}
