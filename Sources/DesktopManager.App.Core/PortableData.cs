namespace DesktopManager.App.Core;

/// <summary>Finds the settings folder of a portable copy.</summary>
public static class PortableData {
    /// <summary>The file that marks a portable copy. The installer leaves it out.</summary>
    public const string MarkerFileName = "DesktopManager.portable";

    /// <summary>Gets whether a path is the settings folder of a portable copy.</summary>
    /// <param name="applicationDirectory">Folder that contains the app.</param>
    /// <param name="directory">Path to check.</param>
    /// <returns><c>true</c> when the copy is portable and keeps its settings there.</returns>
    public static bool IsDataDirectory(string applicationDirectory, string? directory) =>
        directory != null && File.Exists(Path.Combine(applicationDirectory, MarkerFileName)) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
            Path.GetFullPath(Path.Combine(applicationDirectory, "Data")), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the folder where a portable copy keeps its settings.</summary>
    /// <param name="applicationDirectory">Folder that contains the app.</param>
    /// <returns>The Data folder, or null when this copy uses the settings of the Windows user.</returns>
    /// <exception cref="IOException">The portable copy cannot write next to the app.</exception>
    public static string? Find(string applicationDirectory) {
        if (!File.Exists(Path.Combine(applicationDirectory, MarkerFileName))) {
            return null;
        }
        string directory = Path.Combine(applicationDirectory, "Data");
        Directory.CreateDirectory(directory);
        // Fail now, not when the first setting is lost.
        using (new FileStream(Path.Combine(directory, $".write-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        return directory;
    }
}
