using System.Text;

namespace DesktopManager.Cli;

internal enum TaskStepKind { Click, Type, Wait, Done, Stuck }

/// <summary>One reply from the planner. Numbers refer to the listing that was sent with the request.</summary>
/// <param name="SelectOnly">Set for clicks that did not ask. They may select an item, but not run its action.</param>
internal sealed record TaskStep(TaskStepKind Kind, int Number = 0, string Text = "", bool SelectOnly = false) {
    internal static TaskStep? Parse(string? reply) {
        string line = (reply ?? "").Trim();
        if (line.Length is 0 or > 1024 || line.Any(char.IsControl)) {
            return null;
        }
        string[] parts = line.Split(' ', 3);
        string rest = line[parts[0].Length..].Trim();
        switch (parts[0].ToLowerInvariant()) {
            case "wait" when rest.Length == 0:
                return new TaskStep(TaskStepKind.Wait);
            case "done" when rest.Length > 0:
                return new TaskStep(TaskStepKind.Done, Text: rest);
            case "stuck" when rest.Length > 0:
                return new TaskStep(TaskStepKind.Stuck, Text: rest);
            case "click" when parts.Length == 2 && Numbered(parts[1], out int target):
                return new TaskStep(TaskStepKind.Click, target);
            case "type" when parts.Length == 3 && Numbered(parts[1], out int field):
                return new TaskStep(TaskStepKind.Type, field, parts[2]);
            default:
                return null;
        }
    }

    private static bool Numbered(string text, out int number) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number) && number > 0;
}

/// <summary>A control as the planner and the user see it. Password fields never become one.</summary>
/// <param name="State">Checked or selected, in words.</param>
/// <param name="Content">Fingerprint of the whole name and value. The shown texts are shortened.</param>
internal sealed record TaskControl(string Key, string Type, string Name, string Value, bool Enabled, bool CanClick, bool CanType,
    string State = "", string Content = "") {
    internal const int TextLimit = 160;

    internal string Label => $"{(Type.Length == 0 ? "control" : Type)} “{(Name.Length == 0 ? "no name" : Name)}”";

    // Pages and documents can contain line breaks that would forge extra list entries.
    internal static string Clean(string? text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return "";
        }
        var line = new StringBuilder();
        foreach (char c in text) {
            if (line.Length >= TextLimit) {
                return line.Append('…').ToString();
            }
            if (!char.IsWhiteSpace(c) && !char.IsControl(c)) {
                line.Append(c == '"' ? '\'' : c);
            } else if (line.Length > 0 && line[^1] != ' ') {
                line.Append(' ');
            }
        }
        return line.ToString().TrimEnd();
    }
}

internal sealed record TaskView(IReadOnlyList<TaskControl> Controls, bool Partial = false) {
    internal string Describe() {
        var text = new StringBuilder();
        for (int i = 0; i < Controls.Count; i++) {
            var control = Controls[i];
            string use = !control.Enabled ? "off" : (control.CanClick, control.CanType) switch {
                (true, true) => "click, type", (true, false) => "click", (false, true) => "type", _ => "read only"
            };
            text.Append(i + 1).Append(". ").Append(control.Type).Append(" \"").Append(control.Name).Append('"');
            if (control.Value.Length > 0 && control.Value != control.Name) {
                text.Append(" = \"").Append(control.Value).Append('"');
            }
            if (control.State.Length > 0) {
                text.Append(" [").Append(control.State).Append(']');
            }
            text.Append(" (").Append(use).Append(")\n");
        }
        if (Partial) {
            text.Append("The list is incomplete.\n");
        }
        return text.ToString();
    }

    internal bool Same(TaskView other) => Partial == other.Partial && Controls.SequenceEqual(other.Controls);
}

internal enum TaskActOutcome {
    /// <summary>Delivered. For typing, the field was read back.</summary>
    Applied,
    /// <summary>Typed, but the field shows other text.</summary>
    Differs,
    /// <summary>Not delivered. Another step can be tried.</summary>
    Refused,
    /// <summary>Not delivered, because the control is no longer as it was shown.</summary>
    Changed,
    /// <summary>Not delivered, because the user did not stop typing.</summary>
    Busy,
    /// <summary>Possibly delivered. Repeating it could do it twice.</summary>
    Unknown
}

/// <summary>The one window a task may use.</summary>
internal interface ITaskWindow {
    /// <summary>Returns null when the window is gone or is waiting on a dialog.</summary>
    TaskView? Read(CancellationToken token);
    /// <summary>Why the window cannot be relied on right now, or null.</summary>
    string? Obstacle();
    TaskActOutcome Act(TaskStep step, TaskControl control, CancellationToken token);
}

internal sealed record TaskReport(bool Finished, string Message, int Steps);

/// <summary>Looks at one window, asks for one step, does it, looks again. It stops rather than guess.</summary>
internal sealed class BackgroundTask {
    internal const int MaximumSteps = 20;
    internal const int MaximumRequest = 32000;
    internal const string WindowUnavailable = "The window closed, or it is waiting for an answer in another dialog.";
    private const int UnchangedLimit = 3;

    // Selecting one of these changes what is shown. Buttons, links and menu items can send, buy or delete.
    private static readonly string[] Navigation = ["TabItem", "ListItem", "TreeItem"];

    private readonly ITaskWindow _window;
    private readonly Func<string, CancellationToken, Task<string?>> _plan;
    private readonly Func<string, CancellationToken, Task<bool>> _approve;
    private readonly Action<string> _log;
    private readonly TimeSpan _settle;

    internal BackgroundTask(ITaskWindow window, Func<string, CancellationToken, Task<string?>> plan,
        Func<string, CancellationToken, Task<bool>> approve, Action<string> log, TimeSpan? settle = null) {
        _window = window;
        _plan = plan;
        _approve = approve;
        _log = log;
        _settle = settle ?? TimeSpan.FromSeconds(3);
    }

    internal static bool NeedsApproval(TaskStep step, TaskControl control, bool askEveryStep) =>
        askEveryStep || (step.Kind == TaskStepKind.Click &&
            !(Navigation.Contains(control.Type, StringComparer.Ordinal) &&
            (control.State.StartsWith("selected", StringComparison.Ordinal) || control.State.StartsWith("not selected", StringComparison.Ordinal))));

    internal static string Request(string goal, IReadOnlyList<string> history, TaskView view) =>
        $"GOAL\n{goal}\n\nSTEPS SO FAR\n{(history.Count == 0 ? "none" : string.Join("\n", history))}\n\nWINDOW\n{view.Describe()}";

    /// <param name="askEveryStep">Read for each step, so a change during the task counts from the next step on.</param>
    internal async Task<TaskReport> Run(string goal, Func<bool> askEveryStep, CancellationToken token) {
        var history = new List<string>();
        int unchanged = 0;
        var ineffective = new HashSet<TaskControl>();
        TaskView? view = await FirstLook(token);
        for (int number = 1; number <= MaximumSteps; number++) {
            if (view == null) {
                return Stop(WindowUnavailable);
            }
            if (_window.Obstacle() is { } early) {
                return Stop(early);
            }
            string request = Request(goal, history, view);
            if (request.Length > MaximumRequest) {
                return Stop("The window has too much text for this version.");
            }
            var step = TaskStep.Parse(await _plan(request, token));
            token.ThrowIfCancellationRequested();
            if (step == null) {
                return Stop("The reply was not a supported step.");
            }
            if (step.Kind is TaskStepKind.Done or TaskStepKind.Stuck) {
                return new TaskReport(step.Kind == TaskStepKind.Done, step.Text, number - 1);
            }

            string label = "Wait";
            TaskControl? clicked = null;
            string result;
            if (step.Kind == TaskStepKind.Wait) {
                await Task.Delay(_settle, token);
                result = "waited";
            } else {
                if (step.Number > view.Controls.Count) {
                    return Stop("The reply named a control that is not in the window.");
                }
                var control = view.Controls[step.Number - 1];
                bool type = step.Kind == TaskStepKind.Type;
                label = type ? $"In {control.Label}, type “{step.Text}”" : $"Click {control.Label}";
                if (!control.Enabled || !(type ? control.CanType : control.CanClick)) {
                    result = "not possible in the background";
                } else {
                    if (!type && ineffective.Contains(control)) {
                        return Stop($"{label} showed no effect. It may still have worked, so it was not repeated.");
                    }
                    if (NeedsApproval(step, control, askEveryStep())) {
                        if (!await _approve(label, token)) {
                            return Stop("You declined a step.");
                        }
                        // The answer can take minutes. It covers this control as it was shown, nothing else.
                        var current = await Look(token);
                        if (current == null) {
                            return Stop(WindowUnavailable);
                        }
                        if (!current.Controls.Contains(control)) {
                            history.Add($"{number}. {label}: skipped, the control changed first");
                            _log($"{label}  ·  skipped, the control changed first");
                            view = current;
                            continue;
                        }
                        // What changed while the question waited is not an effect of this step.
                        view = current;
                    } else if (!type) {
                        step = step with { SelectOnly = true };
                    }
                    if (_window.Obstacle() is { } late) {
                        return Stop(late);
                    }
                    // After Stop, an abandoned step ends at its own check before anything is sent.
                    var outcome = await Task.Run(() => _window.Act(step, control, token), token).WaitAsync(token);
                    if (outcome == TaskActOutcome.Unknown) {
                        return Stop($"{label} may or may not have happened. Check the window, and any dialog it opened, before trying again.");
                    }
                    if (outcome == TaskActOutcome.Busy) {
                        return Stop($"{label} was not done, because there was no pause in your typing.");
                    }
                    clicked = !type && outcome == TaskActOutcome.Applied ? control : null;
                    result = outcome switch {
                        TaskActOutcome.Applied => "done",
                        TaskActOutcome.Differs => "typed, but the field shows other text",
                        TaskActOutcome.Changed => "skipped, the control changed first",
                        _ => "refused by the app"
                    };
                }
            }

            var next = await Settle(view, token);
            if (next != null) {
                bool same = next.Same(view);
                unchanged = same ? unchanged + 1 : 0;
                if (!same) {
                    ineffective.Clear();
                } else if (clicked != null) {
                    ineffective.Add(clicked);
                }
                result += same ? ", nothing visible changed" : ", the window changed";
            }
            history.Add($"{number}. {label}: {result}");
            _log($"{label}  ·  {result}");
            if (unchanged >= UnchangedLimit) {
                return new TaskReport(false, $"Nothing changed after {UnchangedLimit} steps.", number);
            }
            view = next;
        }
        return Stop($"Stopped after {MaximumSteps} steps.");

        TaskReport Stop(string message) => new(false, message, history.Count);
    }

    // An app that stops answering must not hold up Stop. The abandoned read has no effect on the window.
    private Task<TaskView?> Look(CancellationToken token) => Task.Run(() => _window.Read(token), token).WaitAsync(token);

    // Browsers describe a page only after someone asks, so the first answers can lack most of it.
    private async Task<TaskView?> FirstLook(CancellationToken token) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = await Look(token);
        while (last != null && clock.Elapsed < _settle) {
            await Task.Delay(400, token);
            var next = await Look(token);
            if (next == null || next.Same(last)) {
                return next;
            }
            last = next;
        }
        return last;
    }

    // Returns early once a change has stopped moving, so a quick app is not held up by a slow one.
    private async Task<TaskView?> Settle(TaskView before, CancellationToken token) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = await Look(token);
        while (last != null && clock.Elapsed < _settle) {
            await Task.Delay(100, token);
            var next = await Look(token);
            if (next == null || (next.Same(last) && !next.Same(before))) {
                return next;
            }
            last = next;
        }
        return last;
    }
}
