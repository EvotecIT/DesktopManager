namespace DesktopManager.App.Core;

/// <summary>Validates an entire workflow before resolving any windows or applications.</summary>
public static class DesktopWorkflow {
    /// <summary>Application names offered to the planner. Installation paths stay local.</summary>
    public static IReadOnlyList<string> AppKeys { get; } = Array.AsReadOnly(new[] {
        "notepad", "calculator", "paint", "charmap", "edge", "chrome", "firefox", "vscode", "visualstudio"
    });

    /// <summary>Exact process stem for an already open window, without wildcard or path syntax.</summary>
    public static bool IsProcessName(string value) =>
        value.Length is > 0 and <= 72 && char.IsLetterOrDigit(value[0]) &&
        value.All(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_') &&
        !value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !value.Contains("..") && !value.EndsWith('.');

    /// <summary>Accepts a single line of local actions. Model replies have a narrower vocabulary.</summary>
    public static string[]? Parse(string? text, bool fromAssistant) {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1024 || text.Any(char.IsControl)) { return null; }
        try {
            return Validate(text.Split('|', StringSplitOptions.TrimEntries), fromAssistant);
        } catch (ArgumentException) {
            return null;
        }
    }

    internal static string[] Validate(IReadOnlyList<string> actions, bool fromAssistant) {
        if (actions.Count is < 1 or > CustomCommands.MaxSteps) {
            throw new ArgumentException($"Choose between 1 and {CustomCommands.MaxSteps} steps.");
        }
        var steps = new string[actions.Count];
        var launches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool placement = false, recovery = false;
        for (int i = 0; i < steps.Length; i++) {
            var action = actions[i];
            var command = LocalDesktopCommand.Parse(action)
                ?? throw new ArgumentException($"Choose a built-in command for step {i + 1}.");
            if (fromAssistant && command.Kind == DesktopCommandKind.Launch && !AppKeys.Contains(command.Application!)) {
                throw new ArgumentException("Local application aliases are unavailable to the assistant.");
            }
            if (fromAssistant && command.Kind is not (DesktopCommandKind.PlaceApp or DesktopCommandKind.Launch) &&
                LocalDesktopCommand.ParseSuggestion(action) == null) {
                throw new ArgumentException("Unsupported suggestion.");
            }
            if (steps.Length > 1 && command.Kind is DesktopCommandKind.Remember or DesktopCommandKind.CheckTaskbar or DesktopCommandKind.BackToWork) {
                throw new ArgumentException("Save Remember layout, Back to work and Check taskbar as separate shortcuts.");
            }
            if (command.Kind == DesktopCommandKind.Place) {
                if (placement) { throw new ArgumentException("Use one placement for the last active window. Choose an app for other placements."); }
                placement = true;
            }
            if (command.Kind == DesktopCommandKind.Launch && !launches.Add(command.Application!)) {
                throw new ArgumentException("Launch each app at most once in a workflow.");
            }
            if (command.Kind is DesktopCommandKind.Restore or DesktopCommandKind.Undo) {
                if (recovery) { throw new ArgumentException("Use one restore or undo per sequence."); }
                recovery = true;
            }
            steps[i] = string.Join(" ", action.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        return steps;
    }
}
