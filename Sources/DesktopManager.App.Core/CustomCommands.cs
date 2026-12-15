using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopManager.App.Core;

/// <summary>Local names for single built-in commands. Never applied to model responses.</summary>
public sealed class CustomCommands {
    private readonly Dictionary<string, string> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Saved phrases in display order.</summary>
    public IEnumerable<string> Phrases => _entries.Keys.Order(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the underlying instruction for the exact phrase.</summary>
    public string? Lookup(string text) => _entries.GetValueOrDefault(Normalize(text));

    private static string Normalize(string text) => string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Return a new list so the caller can commit it only after successful persistence.</summary>
    public CustomCommands With(string phrase, string action) {
        var next = Copy();
        next.Add(phrase, action);
        return next;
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

    private void Add(string phrase, string action) {
        if (string.IsNullOrWhiteSpace(phrase) || phrase.Length > 60 || !phrase.Any(char.IsLetter) ||
            phrase.Any(c => c != ' ' && !char.IsLetterOrDigit(c))) {
            throw new ArgumentException("Use letters, numbers and spaces with at least one letter.");
        }
        phrase = Normalize(phrase);
        if (LocalDesktopCommand.Parse(phrase) != null || _entries.ContainsKey(phrase)) {
            throw new ArgumentException("That phrase is already in use. Choose a different name.");
        }
        if (LocalDesktopCommand.Parse(action) == null) {
            throw new ArgumentException("Enter one built-in command, such as “restore displays”.");
        }
        if (_entries.Count >= 64) { throw new ArgumentException("Remove a phrase before adding another. The limit is 64."); }
        _entries.Add(phrase, Normalize(action));
    }

    /// <summary>Read and validate the entire saved vocabulary before making any phrase available.</summary>
    public static CustomCommands Parse(string json) {
        var items = JsonSerializer.Deserialize(json, CustomCommandsJson.Default.DictionaryStringString)
            ?? throw new InvalidDataException("Missing custom commands.");
        var result = new CustomCommands();
        foreach (var entry in items) { result.Add(entry.Key, entry.Value); }
        return result;
    }

    /// <summary>Write a workspace vocabulary without recording command history.</summary>
    public string Serialize() => JsonSerializer.Serialize(_entries, CustomCommandsJson.Default.DictionaryStringString);

    /// <summary>Finite local speech grammar. Display numbers above five are available through saved phrases.</summary>
    public string[] VoicePhrases() {
        var phrases = new List<string> {
            "detect displays", "identify displays", "pause hotkeys", "resume hotkeys", "remember layout",
            "preview layout", "restore displays", "undo restore", "check taskbar"
        };
        foreach (string position in LocalDesktopCommand.Placements) {
            phrases.Add(position.ToLowerInvariant());
            foreach (string number in new[] { "one", "two", "three", "four", "five" }) {
                phrases.Add($"monitor {number} {position.ToLowerInvariant()}");
            }
        }
        phrases.AddRange(Phrases);
        return phrases.ToArray();
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class CustomCommandsJson : JsonSerializerContext { }
