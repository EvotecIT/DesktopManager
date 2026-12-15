#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopManager;

[JsonConverter(typeof(JsonStringEnumConverter<MissingAppPolicy>))]
internal enum MissingAppPolicy { Ask, LeaveClosed, Select }

internal sealed record RecoveryPolicy(bool RestoreWindows = true, MissingAppPolicy Missing = MissingAppPolicy.Ask);
internal sealed record ApplicationRule(string Process, RecoveryPolicy Policy);

// Only the recipe travels between machines. It cannot grant launch approval or enable unattended actions.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record WorkspaceRecipe(string Name, string ActionName, RecoveryPolicy Default, ApplicationRule[] Rules) {
    internal static WorkspaceRecipe Create(string name) => new(name.Trim(), "Back to work", new(), []);

    internal RecoveryPolicy For(string process) =>
        Rules.FirstOrDefault(r => string.Equals(r.Process, process, StringComparison.OrdinalIgnoreCase))?.Policy ?? Default;

    internal WorkspaceRecipe WithRule(string process, RecoveryPolicy? policy) {
        string key = process.Trim();
        var rules = Rules.Where(r => !r.Process.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (policy != null) { rules.Add(new(key, policy)); }
        return (this with { Rules = rules.ToArray() }).Validate();
    }

    internal WorkspaceRecipe Validate() {
        static bool Label(string? text, int limit) =>
            !string.IsNullOrWhiteSpace(text) && text.Length <= limit && text.Trim() == text && !text.Any(char.IsControl);
        static bool Valid(RecoveryPolicy? policy) => policy != null && Enum.IsDefined(policy.Missing);
        if (!Label(Name, 60) || !Label(ActionName, 32) || !Valid(Default) || Rules == null) {
            throw new InvalidDataException("Enter a profile name and action label and check the recovery choices.");
        }
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in Rules) {
            if (rule == null || !Label(rule.Process, 255) || rule.Process.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !Valid(rule.Policy) || !keys.Add(rule.Process)) {
                throw new InvalidDataException("Use one rule per process name, without a path.");
            }
        }
        return this;
    }

    internal string Export() => JsonSerializer.Serialize(Validate(), DesktopManagerJsonContext.Indented.WorkspaceRecipe);
    internal static WorkspaceRecipe Import(string text) =>
        JsonSerializer.Deserialize(text, DesktopManagerJsonContext.Default.WorkspaceRecipe)?.Validate()
        ?? throw new InvalidDataException("The profile is empty.");
}

internal sealed record WorkspaceProfile(Guid Id, WorkspaceRecipe Recipe) {
    // Preserve all existing layout and settings paths for the original profile.
    internal string DirectoryIn(string root) => Id == Guid.Empty ? root : Path.Combine(root, "Profiles", Id.ToString("N"));
}

internal sealed record WorkspaceProfiles(Guid ActiveId, WorkspaceProfile[] Items) {
    internal static WorkspaceProfiles Initial => new(Guid.Empty, [new(Guid.Empty, WorkspaceRecipe.Create("Default"))]);
    [JsonIgnore] internal WorkspaceProfile Active => Items.Single(p => p.Id == ActiveId);

    private WorkspaceProfiles Validate() {
        if (Items == null || Items.Any(p => p?.Recipe == null) ||
            !Items.Any(p => p.Id == ActiveId) || !Items.Any(p => p.Id == Guid.Empty) ||
            Items.Select(p => p.Id).Distinct().Count() != Items.Length) {
            throw new InvalidDataException("The workspace profile list is invalid.");
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items) {
            if (!names.Add(item.Recipe.Validate().Name)) {
                throw new InvalidDataException("Choose a different profile name. That name is already in use.");
            }
        }
        return this;
    }

    internal WorkspaceProfiles Select(Guid id) => (this with { ActiveId = id }).Validate();
    internal WorkspaceProfiles Add(WorkspaceRecipe recipe) {
        var profile = new WorkspaceProfile(Guid.NewGuid(), recipe);
        return new WorkspaceProfiles(profile.Id, [.. Items, profile]).Validate();
    }

    internal WorkspaceProfiles Update(WorkspaceRecipe recipe) =>
        (this with { Items = Items.Select(p => p.Id == ActiveId ? p with { Recipe = recipe } : p).ToArray() }).Validate();

    internal WorkspaceProfiles RemoveActive() {
        if (ActiveId == Guid.Empty) { throw new InvalidOperationException("Keep the original workspace profile."); }
        return new WorkspaceProfiles(Guid.Empty, Items.Where(p => p.Id != ActiveId).ToArray()).Validate();
    }

    internal static WorkspaceProfiles Load(string root) {
        string file = Path.Combine(root, "profiles.json");
        if (!File.Exists(file)) { return Initial; }
        return JsonSerializer.Deserialize(File.ReadAllText(file), DesktopManagerJsonContext.Default.WorkspaceProfiles)?.Validate()
            ?? throw new InvalidDataException("The workspace profile list is empty.");
    }

    internal void Save(string root) => AtomicFileWriter.WriteAllText(Path.Combine(root, "profiles.json"),
        JsonSerializer.Serialize(Validate(), DesktopManagerJsonContext.Indented.WorkspaceProfiles));

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.10240.0")]
    internal WorkspaceProfiles Duplicate(string root, string name) {
        var next = Add(Active.Recipe with { Name = name.Trim() });
        var source = Active.DirectoryIn(root);
        var target = next.Active.DirectoryIn(root);
        if (Directory.Exists(target)) { throw new IOException("The new profile folder already exists."); }
        // Copy only recognized snapshots. Periodic capture and startup stay off in a new profile.
        var written = new List<string>();
        void Copy(string file, string destination) {
            if (!File.Exists(file)) { return; }
            WorkspaceRecoveryService.Write(destination, WorkspaceRecoveryService.Read(file));
            written.Add(destination);
        }
        try {
            Copy(WorkspaceRecoverySettings.GetSnapshotPath(source), WorkspaceRecoverySettings.GetSnapshotPath(target));
            string displays = Path.Combine(source, "Displays");
            if (Directory.Exists(displays)) {
                foreach (string file in Directory.EnumerateFiles(displays, "*.json")) {
                    string key = Path.GetFileNameWithoutExtension(file);
                    if (key.Length == 64 && key.All(Uri.IsHexDigit)) {
                        Copy(file, Path.Combine(target, "Displays", Path.GetFileName(file)));
                    }
                }
            }
            next.Save(root);
            return next;
        } catch {
            foreach (var file in written) { File.Delete(file); }
            foreach (var folder in new[] { Path.Combine(target, "Displays"), target }) {
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) { Directory.Delete(folder); }
            }
            throw;
        }
    }
}
#endif
