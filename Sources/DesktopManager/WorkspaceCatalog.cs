#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopManager;

internal sealed record WorkspaceApplication(string Alias, string Executable) {
    [JsonIgnore] internal string Process => Path.GetFileNameWithoutExtension(Executable);
    [JsonIgnore] internal string Key => "@" + Alias;

    internal static string LocalPath(string path) {
        if (string.IsNullOrWhiteSpace(path) || path.Length < 4 || path[1] != ':' || !char.IsAsciiLetter(path[0]) ||
            !Path.IsPathFullyQualified(path) || path[2] != '\\' || path.Substring(2).Contains(':') ||
            path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(path))) {
            throw new InvalidDataException("Choose a local executable on a fixed drive, without arguments.");
        }
        return Path.GetFullPath(path);
    }

    internal static bool Available(string path) {
        try {
            return new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Fixed && File.Exists(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    internal WorkspaceApplication Validate() {
        if (string.IsNullOrEmpty(Alias) || Alias.Length > 48 || !char.IsAsciiLetterOrDigit(Alias[0]) ||
            Alias.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_') ||
            Alias != Alias.ToLowerInvariant() || LocalPath(Executable) != Executable) {
            throw new InvalidDataException("Use a short alias starting with a letter or number. Only letters, numbers, - and _ are allowed.");
        }
        return this;
    }
}

internal sealed record WorkspaceCatalog(WorkspaceApplication[] Apps) {
    internal static WorkspaceCatalog Empty => new([]);

    internal WorkspaceApplication? Find(string key) =>
        Apps.FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    internal string? KeyFor(string process) {
        string? known = WorkspaceAppRecovery.CatalogKey(process);
        return Apps.FirstOrDefault(a => a.Process.Equals(process, StringComparison.OrdinalIgnoreCase) ||
            (known != null && known == WorkspaceAppRecovery.CatalogKey(a.Process)))?.Key ?? known;
    }

    private WorkspaceCatalog Validate() {
        if (Apps == null || Apps.Any(a => a == null)) { throw new InvalidDataException("Invalid application list."); }
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in Apps) {
            app.Validate();
            string? known = WorkspaceAppRecovery.CatalogKey(app.Process);
            if (!keys.Add(app.Key) || !processes.Add(known == null ? "process:" + app.Process : "app:" + known)) {
                throw new InvalidDataException("This alias or application is already approved. Remove the old entry to replace it.");
            }
        }
        return this;
    }

    internal WorkspaceCatalog Approve(string alias, string path) {
        var entry = new WorkspaceApplication(alias.Trim().ToLowerInvariant(), WorkspaceApplication.LocalPath(path.Trim())).Validate();
        if (!WorkspaceApplication.Available(entry.Executable)) { throw new FileNotFoundException("Choose an existing application."); }
        return new WorkspaceCatalog([.. Apps, entry]).Validate();
    }

    internal WorkspaceCatalog Remove(string key) => new(Apps.Where(a => a.Key != key).ToArray());

    internal static WorkspaceCatalog Load(string root) {
        string file = Path.Combine(root, "applications.json");
        if (!File.Exists(file)) { return Empty; }
        return JsonSerializer.Deserialize(File.ReadAllText(file), DesktopManagerJsonContext.Default.WorkspaceCatalog)?.Validate()
            ?? throw new InvalidDataException("The application list is empty.");
    }

    internal void Save(string root) => AtomicFileWriter.WriteAllText(Path.Combine(root, "applications.json"),
        JsonSerializer.Serialize(Validate(), DesktopManagerJsonContext.Indented.WorkspaceCatalog));
}
#endif
