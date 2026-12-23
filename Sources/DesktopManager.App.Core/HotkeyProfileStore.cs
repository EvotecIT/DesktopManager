using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DesktopManager.App.Core;

/// <summary>
/// Reads and writes DesktopManager hotkey profile JSON documents.
/// </summary>
public static class HotkeyProfileStore {
    private const string OrganizationFolder = "Evotec";
    private const string ProductFolder = "DesktopManager";
    private const string HotkeysFolder = "Hotkeys";
    private const string ProfileFileName = "profile.json";
    private static readonly JsonSerializerOptions JsonOptions = new() {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
    private static readonly HotkeyProfileJsonContext JsonContext = new(JsonOptions);

    /// <summary>
    /// Gets the default per-user profile path.
    /// </summary>
    /// <returns>The default hotkey profile path under AppData.</returns>
    public static string GetDefaultProfilePath() {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, OrganizationFolder, ProductFolder, HotkeysFolder, ProfileFileName);
    }

    /// <summary>
    /// Loads an existing profile or creates and saves the default profile.
    /// </summary>
    /// <param name="path">Profile JSON path.</param>
    /// <returns>The loaded or newly created profile.</returns>
    public static HotkeyProfile LoadOrCreate(string path) {
        if (string.IsNullOrWhiteSpace(path)) {
            throw new ArgumentException("Profile path cannot be empty.", nameof(path));
        }

        if (!File.Exists(path)) {
            HotkeyProfile defaultProfile = HotkeyProfileDefaults.CreateDefaultProfile();
            Save(path, defaultProfile);
            return defaultProfile;
        }

        using FileStream stream = File.OpenRead(path);
        HotkeyProfile? profile = JsonSerializer.Deserialize(stream, JsonContext.HotkeyProfile);
        if (profile == null) {
            throw new InvalidDataException("DesktopManager hotkey profile JSON did not contain a profile document.");
        }

        HotkeyProfileDefaults.ApplyRuntimeDefaults(profile);
        return profile;
    }

    /// <summary>
    /// Copies a profile, so an edit can be saved before it replaces the profile in use.
    /// </summary>
    /// <param name="profile">Profile to copy.</param>
    /// <returns>An independent profile with the same values.</returns>
    public static HotkeyProfile Clone(HotkeyProfile profile) {
        return JsonSerializer.Deserialize(JsonSerializer.Serialize(profile, JsonContext.HotkeyProfile), JsonContext.HotkeyProfile)!;
    }

    /// <summary>
    /// Saves a hotkey profile as source-generated JSON.
    /// </summary>
    /// <param name="path">Profile JSON path.</param>
    /// <param name="profile">Profile to save.</param>
    public static void Save(string path, HotkeyProfile profile) {
        if (string.IsNullOrWhiteSpace(path)) {
            throw new ArgumentException("Profile path cannot be empty.", nameof(path));
        }

        if (profile == null) {
            throw new ArgumentNullException(nameof(profile));
        }

        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) {
            Directory.CreateDirectory(directory);
        }

        string tempPath = Path.Combine(
            directory ?? Path.GetTempPath(),
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        try {
            using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                JsonSerializer.Serialize(stream, profile, JsonContext.HotkeyProfile);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path)) {
                File.Replace(tempPath, path, null);
            } else {
                File.Move(tempPath, path);
            }
        } finally {
            if (File.Exists(tempPath)) {
                File.Delete(tempPath);
            }
        }
    }
}
