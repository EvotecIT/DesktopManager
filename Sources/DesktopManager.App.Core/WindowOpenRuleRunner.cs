using System.Collections.Concurrent;

namespace DesktopManager.App.Core;

/// <summary>
/// Runs saved rules once for each window that opens.
/// </summary>
/// <remarks>
/// A window counts as opened the first time it is shown. Windows that were already visible at startup, and windows that
/// an app hides and shows again, stay where they are. Many apps set their title after the window appears, so a new window
/// is checked for a short time before it is ignored.
/// </remarks>
public sealed class WindowOpenRuleRunner : IDisposable {
    private readonly Func<IntPtr, WindowRuleObservation?> _observe;
    private readonly Func<WindowRuleObservation, WindowRuleEvaluation> _evaluate;
    private readonly Action<WindowRuleEvaluation, WindowRuleObservation, Func<bool>> _apply;
    private readonly Func<bool> _isSuspended;
    private readonly Func<bool> _isWaiting;
    private readonly TimeSpan _settleTime;
    private readonly TimeSpan _interval;
    private readonly ConcurrentDictionary<IntPtr, object> _windows = new();
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Creates a runner.</summary>
    /// <param name="existing">Windows that were already visible and must not be moved.</param>
    /// <param name="observe">Reads a window, or returns null while it cannot be placed yet.</param>
    /// <param name="evaluate">Finds the rule for a window.</param>
    /// <param name="apply">
    /// Applies a matching rule. The last argument returns false once the rule must not run any more, for example because the
    /// window closed while the rule was waiting for another placement.
    /// </param>
    /// <param name="isSuspended">Returns true while another feature is opening and placing windows itself.</param>
    /// <param name="isWaiting">Returns true while the displays are changing, so new windows should wait.</param>
    /// <param name="settleTime">How long to wait for a new window to match.</param>
    /// <param name="interval">How often to check a new window.</param>
    public WindowOpenRuleRunner(
        IEnumerable<IntPtr> existing,
        Func<IntPtr, WindowRuleObservation?> observe,
        Func<WindowRuleObservation, WindowRuleEvaluation> evaluate,
        Action<WindowRuleEvaluation, WindowRuleObservation, Func<bool>> apply,
        Func<bool> isSuspended,
        Func<bool> isWaiting,
        TimeSpan settleTime,
        TimeSpan interval) {
        _observe = observe;
        _evaluate = evaluate;
        _apply = apply;
        _isSuspended = isSuspended;
        _isWaiting = isWaiting;
        _settleTime = settleTime;
        _interval = interval;
        foreach (IntPtr handle in existing) {
            _windows[handle] = new object();
        }
    }

    /// <summary>Handles a window becoming visible.</summary>
    /// <param name="handle">Top-level window handle.</param>
    /// <returns>A task that ends when the window was placed or ignored.</returns>
    public Task WindowShown(IntPtr handle) {
        object opening = new();
        // A window that opens during a restore belongs to that restore, so it is remembered but not placed.
        if (_lifetime.IsCancellationRequested || !_windows.TryAdd(handle, opening) || _isSuspended()) {
            return Task.CompletedTask;
        }

        return Task.Run(() => PlaceWhenReadyAsync(handle, opening));
    }

    /// <summary>Forgets a closed window, because Windows can reuse its handle.</summary>
    /// <param name="handle">Window handle.</param>
    public void WindowDestroyed(IntPtr handle) {
        _windows.TryRemove(handle, out _);
    }

    /// <summary>Stops waiting for new windows.</summary>
    public void Dispose() {
        _lifetime.Cancel();
    }

    private bool IsCurrent(IntPtr handle, object opening) => !_lifetime.IsCancellationRequested && !_isSuspended() &&
        _windows.TryGetValue(handle, out object? current) && ReferenceEquals(current, opening);

    private async Task PlaceWhenReadyAsync(IntPtr handle, object opening) {
        long started = Environment.TickCount64;
        while (true) {
            if (!IsCurrent(handle, opening)) {
                return;
            }

            if (_isWaiting()) {
                started = Environment.TickCount64;
            } else if (_observe(handle) is { } window) {
                WindowRuleEvaluation evaluation = _evaluate(window);
                if (evaluation.Matched) {
                    _apply(evaluation, window, () => IsCurrent(handle, opening));
                    return;
                }
            }

            if (Environment.TickCount64 - started >= _settleTime.TotalMilliseconds) {
                return;
            }

            try {
                await Task.Delay(_interval, _lifetime.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return;
            }
        }
    }
}
