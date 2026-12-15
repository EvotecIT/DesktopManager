#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DesktopManager;

/// <summary>Remembers explicit baselines on disk. Only this process can authorize automatic recovery and undo.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.10240.0")]
internal sealed class DisplayRecoverySession {
    private readonly string _root;
    private readonly WorkspaceWindowApi _windows = new();
    private readonly Dictionary<string, DisplayTransition> _remembered = new();
    private readonly List<WindowLayoutMatch> _undo = new();
    private string? _undoKey;
    private string? _restoreKey;
    private bool _firstMove;

    internal DisplayRecoverySession(string root) => _root = root;
    internal bool CanUndo => _undo.Count != 0;
    internal bool Armed => _remembered.Count > 0;

    private WindowPosition[] ReadWindows() => _windows.Capture(false)
        .Where(w => w.ProcessId != Environment.ProcessId && !w.IsCloaked && Eligible(w)).ToArray();

    internal static bool EligibleTarget(WindowInfo window) =>
        !window.IsOwned && !window.IsCloaked && window.ProcessId != Environment.ProcessId &&
        Eligible(new WindowManager().GetWindowPosition(window));

    private static bool Eligible(WindowPosition w) =>
        w.ClassName != "#32770" && w.ProcessName.ToLowerInvariant() is not
            ("credentialuibroker" or "logonui" or "consent" or "winlogon" or "lockapp" or "securityhealthsystray");

    internal static void RequireUnlocked() {
        var session = new DesktopSessionService().GetCurrentSession();
        if (session.IsLocked != false || session.ConnectState != DesktopSessionConnectState.Active) {
            throw new InvalidOperationException("Display recovery is paused until the session is unlocked.");
        }
    }

    internal static void Verify(string key) {
        RequireUnlocked();
        if (DisplayArrangement.Read().Key != key) {
            throw new InvalidOperationException("Displays changed. Check the layout before retrying.");
        }
    }

    internal int Remember(DisplayArrangement arrangement, string? remaining) {
        RequireUnlocked();
        if (remaining != null && arrangement.Displays.Count(d => d.Identity == remaining) != 1) {
            throw new InvalidOperationException("The selected display is missing or ambiguous. Select the remaining display again.");
        }
        var layout = new WindowLayout { CapturedAt = DateTimeOffset.UtcNow, DisplayLayoutKey = arrangement.Key };
        layout.Windows.AddRange(ReadWindows());
        if (layout.Windows.Count == 0) {
            throw new InvalidOperationException("No eligible windows. The previous layout was preserved.");
        }
        Verify(arrangement.Key);
        WorkspaceRecoveryService.Write(arrangement.PathIn(_root), layout);
        _remembered[arrangement.Key] = new DisplayTransition(arrangement, remaining, layout);
        return layout.Windows.Count;
    }

    internal bool Observe(DisplayArrangement arrangement, uint? inputAtHint) {
        RequireUnlocked();
        var transitions = _remembered.Values.ToArray();
        var pending = transitions.Where(t => t.NeedsBaseline(arrangement)).ToArray();
        Verify(arrangement.Key);
        if (pending.Length > 0) {
            var windows = ReadWindows();
            Verify(arrangement.Key);
            uint input = DesktopSessionService.GetLastInputTick();
            foreach (var transition in pending) {
                transition.Record(arrangement, windows, inputAtHint == input, input);
            }
        }
        return _remembered.TryGetValue(arrangement.Key, out var entry) && entry.Return(arrangement) &&
            entry.CanAutomate;
    }

    internal IReadOnlyList<DisplayRecoveryStep> Preview(DisplayArrangement arrangement, bool automatic) {
        RequireUnlocked();
        _remembered.TryGetValue(arrangement.Key, out var transition);
        if (automatic && (transition == null || !transition.Returned || !transition.CanAutomate)) {
            return Array.Empty<DisplayRecoveryStep>();
        }
        string path = arrangement.PathIn(_root);
        if (transition == null && !File.Exists(path)) {
            throw new InvalidOperationException("No snapshot for this display configuration. Choose Remember layout first.");
        }
        var plan = transition != null
            ? transition.Plan(arrangement, ReadWindows(), automatic)
            : DisplayRecoveryPlan.Create(WorkspaceRecoveryService.Read(path), ReadWindows(), arrangement, null, null, false);
        Verify(arrangement.Key);
        return plan;
    }

    internal void BeginRestore(string key) {
        Verify(key);
        _restoreKey = key;
        _firstMove = true;
    }

    internal IReadOnlyList<WindowLayoutMatch> UndoPlan(string key) {
        if (key != _undoKey || !CanUndo) {
            throw new InvalidOperationException("There is no restore to undo for these displays.");
        }
        return _undo.AsEnumerable().Reverse().ToArray();
    }

    internal string Apply(string key, WindowLayoutMatch match, bool undo, uint? input, System.Threading.CancellationToken cancellation,
        Action<WindowLayoutMatch, WindowInfo>? onVerified = null) {
        if (undo ? _undoKey != key || !_undo.Contains(match) : _restoreKey != key) {
            throw new InvalidOperationException("This recovery plan has expired.");
        }
        var before = match.Window ?? throw new InvalidOperationException("No matching window.");
        Verify(key);
        var manager = new WindowManager();
        var info = manager.GetWindow(before.Handle, false, false);
        if (info == null || info.ProcessId != before.ProcessId || info.ThreadId != before.ThreadId) {
            return "Window closed or replaced";
        }
        var now = manager.GetWindowPosition(info);
        now.ThreadId = info.ThreadId;
        if (!WorkspaceWindowPlacement.TryCapture(now) || !DisplayRecoveryPlan.SameWindow(before, now) ||
            !DisplayRecoveryPlan.SamePlacement(before, now)) {
            return "Window changed since preview";
        }
        if (now.IsCloaked || info.IsOwned || !Eligible(now)) {
            return "Window no longer eligible";
        }
        cancellation.ThrowIfCancellationRequested();
        if (input.HasValue && input.Value != DesktopSessionService.GetLastInputTick()) {
            throw new OperationCanceledException();
        }
        var result = _windows.Apply(match);
        if (!result.Applied) {
            return result.Error ?? "Placement could not be verified";
        }
        if (undo) {
            _undo.Remove(match);
        } else {
            if (_firstMove) {
                _undo.Clear();
                _undoKey = key;
                _firstMove = false;
            }
            // Expected post-move geometry with the live identity, even after an application restart.
            now.Left = match.SavedWindow.Left;
            now.Top = match.SavedWindow.Top;
            now.Right = match.SavedWindow.Right;
            now.Bottom = match.SavedWindow.Bottom;
            now.State = match.SavedWindow.State;
            now.RestoreToMaximized = match.SavedWindow.RestoreToMaximized;
            _undo.Add(new WindowLayoutMatch(before, now, WindowLayoutMatchStatus.Matched, 1));
        }
        // Keep the on-screen rectangle from before Apply. Recovery stores normal bounds for
        // minimized and maximized windows, while a command preview uses the visible bounds.
        onVerified?.Invoke(match, info);
        return "Verified";
    }
}
#endif
