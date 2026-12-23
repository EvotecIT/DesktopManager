using System;
using System.IO;

namespace DesktopManager.Tests;

/// <summary>Records session-wide wallpaper changes instead of applying them to the signed-in desktop.</summary>
internal sealed class RecordingMonitorService : MonitorService {
    public RecordingMonitorService(IDesktopManager desktopManager)
        : base(desktopManager) {
    }

    public List<string> SystemWallpaperPaths { get; } = new();

    public bool SystemWallpaperReadable { get; set; } = true;

    internal override bool TryGetSystemWallpaper(out string path) {
        path = string.Empty;
        return SystemWallpaperReadable;
    }

    internal override void SetSystemWallpaper(string path) {
        SystemWallpaperPaths.Add(path);
    }

    internal override Task<MemoryStream> DownloadWallpaperAsync(Uri uri, CancellationToken cancellationToken) {
        return Task.FromResult(new MemoryStream(new byte[] { 1, 2, 3 }));
    }
}

/// <summary>Points stored wallpaper images at a disposable folder.</summary>
internal sealed class TemporaryStateRoot : IDisposable {
    private readonly string _previous = DesktopStateStore.RootDirectory;

    public TemporaryStateRoot() {
        DesktopStateStore.RootDirectory = Path.Combine(Path.GetTempPath(), "DesktopManager.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DesktopStateStore.RootDirectory);
    }

    public void Dispose() {
        string directory = DesktopStateStore.RootDirectory;
        DesktopStateStore.RootDirectory = _previous;
        Directory.Delete(directory, true);
    }
}
