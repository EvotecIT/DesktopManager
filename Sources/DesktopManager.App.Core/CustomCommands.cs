using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopManager.App.Core;

/// <summary>Local names for ordered built-in commands. Never applied to model responses.</summary>
public sealed class CustomCommands {
    private readonly Dictionary<string, string[]> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Saved phrases in display order.</summary>
    public IEnumerable<string> Phrases => _entries.Keys.Order(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets a display label. A sequence cannot be parsed as one command.</summary>
    public string? Lookup(string text) => _entries.TryGetValue(Normalize(text), out var steps) ? string.Join(" → ", steps) : null;

    /// <summary>Returns a copy of the validated steps in execution order.</summary>
    public string[] Steps(string text) => _entries.TryGetValue(Normalize(text), out var steps) ? [.. steps] : [];

    /// <summary>Maximum number of built-in actions per phrase.</summary>
    public const int MaxSteps = 8;

    private static string Normalize(string text) => string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Return a new list so the caller can commit it only after successful persistence.</summary>
    public CustomCommands With(string phrase, string action) => WithSteps(phrase, [action]);

    /// <summary>Validate all steps together before adding a phrase.</summary>
    public CustomCommands WithSteps(string phrase, IReadOnlyList<string> actions) {
        var next = Copy();
        next.Add(phrase, actions);
        return next;
    }

    /// <summary>Change a saved shortcut, preserving pre-existing names that now overlap app commands.</summary>
    public CustomCommands Edit(string original, string phrase, IReadOnlyList<string> actions) {
        string key = Normalize(original);
        if (!_entries.ContainsKey(key)) { throw new ArgumentException("Choose a saved phrase to edit."); }
        var copy = Without(key);
        copy.Add(phrase, actions, keepExistingName: key.Equals(Normalize(phrase), StringComparison.OrdinalIgnoreCase));
        return copy;
    }

    /// <summary>Remove an existing phrase from a copy.</summary>
    public CustomCommands Without(string phrase) {
        var next = Copy();
        next._entries.Remove(Normalize(phrase));
        return next;
    }

    private CustomCommands Copy() {
        var copy = new CustomCommands();
        foreach (var item in _entries) { copy._entries.Add(item.Key, item.Value); }
        return copy;
    }

    private void Add(string phrase, IReadOnlyList<string> actions, bool keepExistingName = false) {
        if (string.IsNullOrWhiteSpace(phrase) || phrase.Length > 60 || !phrase.Any(char.IsLetter) ||
            phrase.Any(c => c != ' ' && !char.IsLetterOrDigit(c))) {
            throw new ArgumentException("Use letters, numbers and spaces with at least one letter.");
        }
        phrase = Normalize(phrase);
        // Keep existing names that became built-ins after the shortcut was saved.
        var reserved = LocalDesktopCommand.Parse(phrase);
        bool legacyName = keepExistingName && reserved != null &&
            (reserved.Application != null || reserved.Kind == DesktopCommandKind.BackToWork ||
                (reserved.Display.HasValue && !phrase.Any(char.IsDigit)));
        if ((reserved != null && !legacyName) || _entries.ContainsKey(phrase)) {
            throw new ArgumentException("That phrase is already in use. Choose a different name.");
        }
        var steps = DesktopWorkflow.Validate(actions, false);
        if (_entries.Count >= 64) { throw new ArgumentException("Remove a phrase before adding another. The limit is 64."); }
        _entries.Add(phrase, steps);
    }

    /// <summary>Read and validate the entire saved vocabulary before making any phrase available.</summary>
    public static CustomCommands Parse(string json) {
        var items = JsonSerializer.Deserialize(json, CustomCommandsJson.Default.DictionaryStringJsonElement)
            ?? throw new InvalidDataException("Missing custom commands.");
        var result = new CustomCommands();
        foreach (var entry in items) {
            var value = entry.Value;
            string[] actions = value.ValueKind switch {
                JsonValueKind.String => [value.GetString()!],
                JsonValueKind.Array => value.Deserialize(CustomCommandsJson.Default.StringArray)!,
                _ => throw new InvalidDataException("Expected a command or a list of steps.")
            };
            result.Add(entry.Key, actions, keepExistingName: true);
        }
        return result;
    }

    /// <summary>Write a workspace vocabulary without recording command history.</summary>
    public string Serialize() {
        var items = new Dictionary<string, JsonElement>();
        foreach (var (name, steps) in _entries) {
            items.Add(name, steps.Length == 1
                ? JsonSerializer.SerializeToElement(steps[0], CustomCommandsJson.Default.String)
                : JsonSerializer.SerializeToElement(steps, CustomCommandsJson.Default.StringArray));
        }
        return JsonSerializer.Serialize(items, CustomCommandsJson.Default.DictionaryStringJsonElement);
    }

    /// <summary>List portable commands and saved phrases without assuming connected displays.</summary>
    public string[] VoicePhrases() => VoicePhrases([]);

    /// <summary>Include numbered placements for the current display map.</summary>
    public string[] VoicePhrases(IEnumerable<int> displays) {
        var numbers = displays.Where(n => n is >= 1 and <= 128).Distinct().Select(LocalDesktopCommand.DisplayNumber).ToArray();
        var phrases = new List<string> {
            "detect displays", "identify displays", "pause hotkeys", "resume hotkeys", "remember layout",
            "preview layout", "restore displays", "undo restore", "check taskbar"
        };
        foreach (string position in LocalDesktopCommand.Placements) {
            phrases.Add(position.ToLowerInvariant());
            foreach (string number in numbers) {
                string phrase = $"monitor {number} {position.ToLowerInvariant()}";
                if (!_entries.ContainsKey(phrase)) { phrases.Add(phrase); }
            }
        }
        if (!_entries.ContainsKey("back to work")) { phrases.Add("back to work"); }
        phrases.AddRange(Phrases);
        return phrases.ToArray();
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class CustomCommandsJson : JsonSerializerContext { }
