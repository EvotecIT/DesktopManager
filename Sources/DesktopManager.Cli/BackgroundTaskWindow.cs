namespace DesktopManager.Cli;

/// <summary>Reads and uses one window through UI Automation and window messages, without the mouse or keyboard.</summary>
internal sealed class BackgroundTaskWindow : ITaskWindow {
    private const int ControlLimit = 200;
    // Browsers take the foreground when a field is filled. Fill it in a pause, so typed keys do not go astray.
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);
    private static readonly string[] Decoration = ["TitleBar", "ScrollBar", "Thumb", "Separator", "Image"];

    // Anything with its own native window accepts messages, a label included. Go by what the control is.
    private static readonly string[] Fields = ["Edit", "Document", "ComboBox", "Spinner"];
    private static readonly string[] Static = ["Text", "Pane", "Window", "Group", "Edit", "Document", "StatusBar", "ToolBar"];

    private readonly DesktopAutomationService _service = new();
    private readonly IntPtr _handle;
    private readonly uint _process;
    private readonly Action<string>? _log;
    private bool _asked;
    private Dictionary<string, WindowControlInfo> _controls = new(StringComparer.Ordinal);

    internal BackgroundTaskWindow(IntPtr handle, uint process, Action<string>? log = null) {
        _handle = handle;
        _process = process;
        _log = log;
    }

    private WindowInfo? Target() {
        var window = _service.GetWindow(_handle, includeHidden: false, includeCloaked: true);
        return window?.ProcessId == _process && MonitorNativeMethods.IsWindowEnabled(_handle) ? window : null;
    }

    private IReadOnlyList<WindowControlTargetInfo> Controls() =>
        _service.GetControls(new WindowQueryOptions { Handle = _handle, IncludeCloaked = true, IncludeEmptyTitles = true },
            new WindowControlQueryOptions { UseUiAutomation = true }, allWindows: false, allControls: true);

    private static bool IsPage(WindowControlTargetInfo target) => target.Control.ControlType == "Document";

    public TaskView? Read(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (Target() == null) {
            return null;
        }
        // Every read decides something, so none may come from the short-lived cache.
        UiAutomationControlService.InvalidateControlCaches();
        var found = Controls();
        if (!_asked) {
            _asked = true;
            if (!found.Any(IsPage) && BrowserPage.Ask(_handle)) {
                // The page follows about a second later.
                for (int i = 0; i < 12 && !found.Any(IsPage); i++) {
                    token.WaitHandle.WaitOne(250);
                    token.ThrowIfCancellationRequested();
                    UiAutomationControlService.InvalidateControlCaches();
                    found = Controls();
                }
            }
        }
        var known = new Dictionary<string, WindowControlInfo>(StringComparer.Ordinal);
        var controls = new List<TaskControl>();
        var offscreen = new HashSet<TaskControl>();
        foreach (var info in found.Select(target => target.Control)) {
            if (info.IsPassword == true || info.Handle == _handle ||
                Decoration.Contains(info.ControlType, StringComparer.Ordinal)) {
                continue;
            }
            string key = info.Handle != IntPtr.Zero ? $"h{info.Handle.ToInt64():X}" : info.RuntimeId;
            bool type = info.SupportsBackgroundText && info.IsPassword == false && Fields.Contains(info.ControlType, StringComparer.Ordinal) &&
                !(info.ControlType == "Document" && info.FrameworkId == "Chrome");
            bool click = info.SupportsBackgroundClick && !Static.Contains(info.ControlType, StringComparer.Ordinal);
            string name = TaskControl.Clean(info.Text);
            string value = info.IsPassword == false ? TaskControl.Clean(info.Value) : "";
            bool repeats = !click && !type && controls.Count > 0 && controls[^1].Name == name;
            if (string.IsNullOrEmpty(key) || known.ContainsKey(key) || repeats ||
                (name.Length == 0 && value.Length == 0 && !type && !click)) {
                continue;
            }
            known.Add(key, info);
            var control = new TaskControl(key, info.ControlType, name, value, info.IsEnabled != false, click, type, info.State, Content(info));
            controls.Add(control);
            if (info.IsOffscreen == true) {
                offscreen.Add(control);
            }
        }
        // Browsers call everything in a covered or minimized window off screen, so leave such controls out only to save room.
        bool partial = controls.Count > ControlLimit;
        if (partial) {
            controls = controls.Where(control => !offscreen.Contains(control))
                .Concat(controls.Where(offscreen.Contains)).Take(ControlLimit).ToList();
        }
        _controls = known;
        return Target() == null ? null : new TaskView(controls, partial);
    }

    private static string Content(WindowControlInfo info) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes($"{info.Text.Length} {info.Text}{(info.IsPassword == false ? info.Value : "")}")));

    public string? Obstacle() => BrowserPage.IsBrowser(_handle) && !BrowserPage.IsShowing(_handle)
        ? "Leave part of this window visible. Browsers and apps built on them stop updating when they are fully covered, minimized or off screen."
        : null;

    public TaskActOutcome Act(TaskStep step, TaskControl control, CancellationToken token) {
        if (!_controls.TryGetValue(control.Key, out var info)) {
            return TaskActOutcome.Changed;
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true) {
            uint input = 0;
            if (!UsesMessages(step, info) && !WaitForPause(clock, out input, token)) {
                return TaskActOutcome.Busy;
            }
            // Taken before the last look, so that no other DesktopManager process can change the control after it.
            using var lease = DesktopInteractionLease.TryAcquire(_handle, DesktopInteractionMode.Background);
            var window = Target();
            if (lease == null || window == null) {
                return TaskActOutcome.Refused;
            }
            string? before = step.Kind == TaskStepKind.Type ? Fingerprint(info) : null;
            // The wait, or the user, may have changed the control since it was shown.
            if (Read(token)?.Controls.Contains(control) != true || !_controls.TryGetValue(control.Key, out info)) {
                return TaskActOutcome.Changed;
            }
            // Reading takes a moment, and typing may have started again.
            void CheckBeforeSending() {
                token.ThrowIfCancellationRequested();
                if (!UsesMessages(step, info) && !(ForegroundInteraction.TryStart(out uint latest) && latest == input)) {
                    throw new InputResumedException();
                }
            }
            try {
                CheckBeforeSending();
                return Dispatch(window, step, info, before, lease, CheckBeforeSending);
            } catch (InputResumedException) {
                // Nothing was sent. Wait for the next pause.
            }
        }
    }

    private sealed class InputResumedException : OperationCanceledException;

    private TaskActOutcome Dispatch(WindowInfo window, TaskStep step, WindowControlInfo info, string? before, DesktopInteractionLease lease, Action checkBeforeSending) {
        using var focus = new FocusKeeper(_handle, () => lease.IsRetained);
        try {
            return step.Kind == TaskStepKind.Type ? Type(window, info, step.Text, before, lease, checkBeforeSending)
                : Click(window, step, info, lease, checkBeforeSending);
        } catch (Exception ex) when (ex is NativeOperationOutcomeUnknownException or UiAutomationMutationOutcomeUnknownException) {
            return TaskActOutcome.Unknown;
        } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException
            or TimeoutException or System.ComponentModel.Win32Exception) {
            return TaskActOutcome.Refused;
        } finally {
            focus.Dispose();
            if (focus.HandedBack > 0) {
                _log?.Invoke($"The app came to the front. Your window was back after {focus.LongestMilliseconds} ms.");
            }
        }
    }

    // Messages leave the foreground alone. Windows Forms check boxes and radio buttons ignore them, but can be toggled.
    private static bool UsesMessages(TaskStep step, WindowControlInfo info) => info.Handle != IntPtr.Zero &&
        (step.Kind == TaskStepKind.Type || !step.SelectOnly && info.ControlType is not ("CheckBox" or "RadioButton"));

    // An app can take a while to find the control, so Stop and new input are checked once more right before it is used.
    private TaskActOutcome Click(WindowInfo window, TaskStep step, WindowControlInfo info, DesktopInteractionLease lease, Action checkBeforeSending) {
        if (UsesMessages(step, info)) {
            checkBeforeSending();
            _service.ClickControl(info);
            return TaskActOutcome.Applied;
        }
        var provider = new UiAutomationControlService();
        if (step.SelectOnly ? provider.TrySelectItem(window, info, checkBeforeSending, lease) : provider.TryInvokeUnchanged(window, info, checkBeforeSending, lease)) {
            return TaskActOutcome.Applied;
        }
        return provider.LastOperationTimedOut ? TaskActOutcome.Unknown : TaskActOutcome.Refused;
    }

    // A native field takes the text as a message. Going through UI Automation would bring its window forward.
    private static DesktopControlObservationOptions Route(WindowControlInfo info) => new() {
        UseUiAutomation = info.Handle == IntPtr.Zero,
        IncludeNativeFallback = info.Handle != IntPtr.Zero,
        MaxTextLength = DesktopTextObservationOptions.MaximumTextLength
    };

    // Taken before the last read, which confirms the content. The write is refused if the text differs from this.
    private string? Fingerprint(WindowControlInfo info) {
        var text = Target() is { } window ? _service.ObserveResolvedControl(window, info, Route(info))?.Text : null;
        return text is { IsComplete: true, ContentFingerprint.Length: > 0 } ? text.ContentFingerprint : null;
    }

    private TaskActOutcome Type(WindowInfo window, WindowControlInfo info, string text, string? before, DesktopInteractionLease lease, Action checkBeforeSending) {
        // A slow provider can still be writing when this returns. The guard keeps the lease until it is done.
        var result = _service.EditResolvedControlText(window, info, new DesktopTextEditRequest { Text = text, ExpectedFingerprint = before },
            Route(info), priorEditContextFingerprint: null, writeGuard: new ControlWriteGuard(checkBeforeSending, checkBeforeSending, lease));
        return result.Success ? TaskActOutcome.Applied : result.FailureCode switch {
            "mutation-outcome-unknown" => TaskActOutcome.Unknown,
            "verification-failed" => TaskActOutcome.Differs,
            "content-changed" => TaskActOutcome.Changed,
            _ => TaskActOutcome.Refused
        };
    }

    private static bool WaitForPause(System.Diagnostics.Stopwatch clock, out uint last, CancellationToken token) {
        last = 0;
        while (clock.Elapsed < LongestWait && ForegroundInteraction.TryStart(out last)) {
            if (unchecked((uint)Environment.TickCount - last) >= Pause.TotalMilliseconds) {
                return true;
            }
            token.WaitHandle.WaitOne(100);
            token.ThrowIfCancellationRequested();
        }
        return false;
    }
}
