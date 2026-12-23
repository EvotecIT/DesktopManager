using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DesktopManager;

/// <summary>
/// Keeps wallpaper images that arrive as data in the per-user state folder. Windows stores only the path of
/// an applied wallpaper and reads the file again later, so the file has to outlive the call that applied it.
/// </summary>
internal static class WallpaperImageStore {
    /// <summary>Most recently applied images kept in addition to every image that is still assigned.</summary>
    internal const int RetainedImages = 10;
    private const int NameLength = 32;

    internal static string DirectoryPath => Path.Combine(DesktopStateStore.RootDirectory, "wallpapers");

    /// <summary>Stores the image under a name derived from its content, so applying it again reuses one file.</summary>
    /// <returns>The physical path, readable by Explorer even when a packaged host redirects its app data.</returns>
    internal static string Save(Stream image) {
        string directory = DirectoryPath;
        Directory.CreateDirectory(directory);
        string pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try {
            string name = Write(image, pending);
            string path = Path.Combine(directory, name);
            var existing = new FileInfo(path);
            if (existing.Exists && existing.Length == new FileInfo(pending).Length) {
                // Mark the image as recently applied; pruning goes by last write time.
                existing.LastWriteTimeUtc = DateTime.UtcNow;
            } else {
                existing.Delete();
                try {
                    File.Move(pending, path);
                } catch (IOException) when (File.Exists(path)) {
                    // Another process stored the same image first.
                }
            }
            return GetPhysicalPath(path);
        } finally {
            TryDelete(pending);
        }
    }

    /// <summary>Deletes stored images that are neither assigned nor among the most recently applied.</summary>
    internal static void Prune(IEnumerable<string> assignedPaths) {
        // Names are unique per image, so they still match when a path was recorded through a redirected folder.
        var assigned = new HashSet<string>(
            assignedPaths.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)),
            StringComparer.OrdinalIgnoreCase);
        var expired = new DirectoryInfo(DirectoryPath).GetFiles()
            .Where(file => IsStoredName(file.Name))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Skip(RetainedImages)
            .Where(file => !assigned.Contains(file.Name));
        foreach (FileInfo file in expired) {
            TryDelete(file.FullName);
        }
    }

    private static string Write(Stream image, string path) {
        long? originalPosition = null;
        if (image.CanSeek) {
            originalPosition = image.Position;
            image.Position = 0;
        }
        try {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            image.CopyTo(file);
            file.Position = 0;
            using SHA256 sha256 = SHA256.Create();
            string hash = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", string.Empty);
            file.Position = 0;
            return hash.Substring(0, NameLength).ToLowerInvariant() + GetExtension(file);
        } finally {
            if (originalPosition.HasValue) {
                image.Position = originalPosition.Value;
            }
        }
    }

    private static string GetExtension(Stream image) {
        var header = new byte[4];
        int length = image.Read(header, 0, header.Length);
        switch (length < 4 ? string.Empty : BitConverter.ToString(header)) {
            case "89-50-4E-47": return ".png";
            case "47-49-46-38": return ".gif";
            case "49-49-2A-00":
            case "4D-4D-00-2A": return ".tif";
            case string signature when signature.StartsWith("FF-D8-FF", StringComparison.Ordinal): return ".jpg";
            case string signature when signature.StartsWith("42-4D", StringComparison.Ordinal): return ".bmp";
            default: return ".img";
        }
    }

    private static bool IsStoredName(string name) {
        string stem = Path.GetFileNameWithoutExtension(name);
        return stem.Length == NameLength && stem.All(character =>
            (character >= '0' && character <= '9') || (character >= 'a' && character <= 'f'));
    }

    private static string GetPhysicalPath(string path) {
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new StringBuilder(32768);
        uint length = MonitorNativeMethods.GetFinalPathNameByHandle(file.SafeFileHandle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) {
            return path;
        }

        string physical = buffer.ToString();
        if (physical.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) {
            return @"\\" + physical.Substring(8);
        }
        return physical.StartsWith(@"\\?\", StringComparison.Ordinal) ? physical.Substring(4) : physical;
    }

    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            DesktopManagerDiagnostics.Report($"Deleting stored wallpaper failed: {ex.Message}");
        }
    }
}
