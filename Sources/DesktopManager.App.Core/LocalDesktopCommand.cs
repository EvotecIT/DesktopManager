using System.Globalization;

namespace DesktopManager.App.Core;

/// <summary>Local actions with no script, shell or model fallback.</summary>
public enum DesktopCommandKind {
    Place, Detect, Identify, PauseHotkeys, ResumeHotkeys, Remember, Preview, Restore, Undo, CheckTaskbar, PlaceApp, Launch, BackToWork
}

/// <summary>A complete command. Display numbers refer to the current DesktopManager map.</summary>
public sealed record LocalDesktopCommand(DesktopCommandKind Kind, int? Display = null, string? Position = null) {
    /// <summary>Launch key, local catalog alias or exact process stem for an existing window. Never a path or arguments.</summary>
    public string? Application { get; init; }

    internal static readonly string[] Placements = [
        "Top Left", "Top", "Top Right", "Left", "Center", "Right", "Bottom Left", "Bottom", "Bottom Right", "Maximize"
    ];

    /// <summary>Parses one complete instruction. Rejects unknown words, multiple actions and invalid numbers.</summary>
    public static LocalDesktopCommand? Parse(string? input) {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 160 || input.Any(char.IsControl)) {
            return null;
        }
        string text = string.Join(" ", input.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        return text switch {
            "check taskbar" => new(DesktopCommandKind.CheckTaskbar),
            "detect displays" or "detect monitors" => new(DesktopCommandKind.Detect),
            "identify displays" or "identify monitors" => new(DesktopCommandKind.Identify),
            "pause hotkeys" => new(DesktopCommandKind.PauseHotkeys),
            "resume hotkeys" => new(DesktopCommandKind.ResumeHotkeys),
            "remember layout" or "remember my layout" or "remember this layout" => new(DesktopCommandKind.Remember),
            "preview layout" or "preview restore" => new(DesktopCommandKind.Preview),
            "restore displays" or "restore my displays" => new(DesktopCommandKind.Restore),
            "back to work" => new(DesktopCommandKind.BackToWork),
            "undo restore" or "undo last restore" => new(DesktopCommandKind.Undo),
            _ when text.StartsWith("place ", StringComparison.Ordinal) => ParseApplication(text, false),
            _ when text.StartsWith("launch ", StringComparison.Ordinal) => ParseApplication(text, true),
            _ => ParsePlacement(text)
        };
    }

    /// <summary>Limits assistant suggestions to placement, inspection and separately confirmed recovery.</summary>
    public static LocalDesktopCommand? ParseSuggestion(string? reply) {
        var command = Parse(reply);
        return command?.Kind is DesktopCommandKind.Place or DesktopCommandKind.Identify or DesktopCommandKind.Detect
            or DesktopCommandKind.Preview or DesktopCommandKind.Restore or DesktopCommandKind.Undo
            or DesktopCommandKind.CheckTaskbar ? command : null;
    }

    private static LocalDesktopCommand? ParseApplication(string text, bool launch) {
        var words = text.Split(' ', 3);
        if (words.Length < 2) { return null; }
        string name = words[1];
        bool alias = name.Length is >= 2 and <= 49 && name[0] == '@' && char.IsAsciiLetterOrDigit(name[1]) &&
            name.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        if (launch ? !alias && !DesktopWorkflow.AppKeys.Contains(name) : !DesktopWorkflow.IsProcessName(name)) { return null; }
        if (words.Length == 2) {
            return launch ? new LocalDesktopCommand(DesktopCommandKind.Launch) { Application = name } : null;
        }
        if (!words[2].StartsWith("monitor ", StringComparison.Ordinal) && !words[2].StartsWith("display ", StringComparison.Ordinal)) {
            return null;
        }
        var placement = ParsePlacement(words[2]);
        if (placement?.Display == null) { return null; }
        return placement with { Kind = launch ? DesktopCommandKind.Launch : DesktopCommandKind.PlaceApp, Application = name };
    }

    private static readonly string[] NumberWords = [
        "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"
    ];

    internal static string DisplayNumber(int number) => number > 0 && number <= NumberWords.Length
        ? NumberWords[number - 1] : number.ToString(CultureInfo.InvariantCulture);

    private static LocalDesktopCommand? ParsePlacement(string text) {
        foreach (var prefix in new[] { "move this window to ", "move window to ", "move to " }) {
            if (text.StartsWith(prefix, StringComparison.Ordinal)) {
                text = text.Substring(prefix.Length);
                break;
            }
        }
        int? display = null;
        if (text.StartsWith("monitor ", StringComparison.Ordinal) || text.StartsWith("display ", StringComparison.Ordinal)) {
            var words = text.Split(' ', 3);
            int number = int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                ? n : Array.IndexOf(NumberWords, words[1]) + 1;
            if (number is < 1 or > 128) { return null; }
            display = number;
            text = words.Length == 3 ? words[2] : "center";
        }
        var position = Array.Find(Placements, p => p.Equals(text, StringComparison.OrdinalIgnoreCase));
        return position == null ? null : new(DesktopCommandKind.Place, display, position);
    }
}
