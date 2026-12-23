using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DesktopManager;

/// <summary>
/// Keeps wallpaper images that arrive as data in the per-user state folder. Windows stores only the path of
/// an applied wallpaper and reads the file again later, so the file has to outlive the call that applied it.
/// </summary>
internal static class WallpaperImageStore {
    /// <summary>Most recently applied images kept in addition to every image that is still assigned.</summary>
    internal const int RetainedImages = 10;
    private const int NameLength = 32;
    private const string PendingExtension = ".tmp";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan UnappliedLifetime = TimeSpan.FromHours(1);
    // Last write time holds the last successful application; this value marks an image that has none yet.
    private static readonly DateTime NeverApplied = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static string DirectoryPath => Path.Combine(DesktopStateStore.RootDirectory, "wallpapers");

    /// <summary>Copies the source before any waiting starts. The copy has no final name and is never applied itself.</summary>
    internal static PendingImage Receive(Stream image) {
        Directory.CreateDirectory(DirectoryPath);
        string pending = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + PendingExtension);
        try {
            return new PendingImage(pending, Write(image, pending));
        } catch {
            TryDelete(pending);
            throw;
        }
    }

    /// <summary>
    /// Takes the lock that keeps other processes from pruning while an image is stored, applied and recorded.
    /// </summary>
    /// <returns>The held lock, or null when it could not be taken in time.</returns>
    internal static IDisposable? TryLock(TimeSpan? timeout = null) {
        string path = Path.Combine(DirectoryPath, "store.lock");
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true) {
            try {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            } catch (UnauthorizedAccessException) {
                return null;
            } catch (IOException) {
                if (elapsed.Elapsed >= (timeout ?? LockTimeout)) {
                    return null;
                }
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>Gives the image its final name, which comes from its content so applying it again reuses one file.</summary>
    /// <param name="image">The received image.</param>
    /// <param name="isLocked">Whether the caller holds the store lock. Without it, another process may already have
    /// chosen the existing file for deletion, so the image gets a new file of its own.</param>
    /// <returns>The physical path, readable by Explorer even when a packaged host redirects its app data.</returns>
    internal static string Store(PendingImage image, bool isLocked) {
        string name = isLocked ? image.Name : Guid.NewGuid().ToString("N") + Path.GetExtension(image.Name);
        string path = Path.Combine(DirectoryPath, name);
        try {
            var existing = new FileInfo(path);
            if (!existing.Exists || existing.Length != new FileInfo(image.Path).Length) {
                File.SetLastWriteTimeUtc(image.Path, NeverApplied);
                existing.Delete();
                File.Move(image.Path, path);
            }
            return GetPhysicalPath(path);
        } finally {
            TryDelete(image.Path);
        }
    }

    /// <summary>Records a successful application, which is what the retained images are ranked by.</summary>
    internal static void MarkApplied(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow);

    /// <summary>
    /// Deletes stored images that are neither assigned nor among the most recently applied. The caller holds the lock.
    /// Files that were never applied stay for a while, because their request may still be waiting to run.
    /// </summary>
    internal static void Prune(IEnumerable<string> assignedPaths) {
        // Names are unique per image, so they still match when a path was recorded through a redirected folder.
        var kept = new HashSet<string>(
            assignedPaths.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1)),
            StringComparer.OrdinalIgnoreCase);
        ILookup<bool, FileInfo> files = new DirectoryInfo(DirectoryPath).GetFiles()
            .Where(file => IsStoredName(file.Name))
            .ToLookup(file => file.Extension != PendingExtension && file.LastWriteTimeUtc > NeverApplied);
        DateTime abandonedBefore = DateTime.UtcNow - UnappliedLifetime;
        var expired = files[true].OrderByDescending(file => file.LastWriteTimeUtc).Skip(RetainedImages)
            .Concat(files[false].Where(file => file.CreationTimeUtc < abandonedBefore))
            .Where(file => !kept.Contains(file.Name));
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

    /// <summary>A received image and the content-based name it will be stored under.</summary>
    internal sealed class PendingImage {
        internal PendingImage(string path, string name) {
            Path = path;
            Name = name;
        }

        internal string Path { get; }
        internal string Name { get; }
    }

    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            DesktopManagerDiagnostics.Report($"Deleting stored wallpaper failed: {ex.Message}");
        }
    }
}
