using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace DesktopManager;

public partial class MonitorService {
    private static void WaitForWallpaperDownload(Func<System.Threading.CancellationToken, System.Threading.Tasks.Task> operation) {
        using var cancellation = new System.Threading.CancellationTokenSource();
        try { WorkerInvocation<bool>.WaitFor(operation(cancellation.Token), "Wallpaper download", 30000); }
        catch {
            cancellation.Cancel();
            throw;
        }
    }

    private void SetStoredWallpaper(Stream stream, Action<string> operation) {
        WallpaperImageStore.PendingImage image = WallpaperImageStore.Receive(stream);
        WallpaperComApartment.Invoke(() => {
            // The worker owns the lock, so it stays held when the caller stops waiting for a slow request.
            using IDisposable? storeLock = WallpaperImageStore.TryLock();
            string path = WallpaperImageStore.Store(image, isLocked: storeLock != null);
            operation(path);
            RecordAppliedWallpaper(path, prune: storeLock != null);
            return true;
        });
    }

    private void RecordAppliedWallpaper(string path, bool prune) {
        try {
            WallpaperImageStore.MarkApplied(path);
            if (prune) {
                WallpaperImageStore.Prune(GetAssignedWallpapers());
            }
        } catch (Exception ex) {
            // An assignment that cannot be read might still use an older image, so keep them all.
            DesktopManagerDiagnostics.Report($"Stored wallpaper cleanup skipped: {ex.Message}");
        }
    }

    private List<string> GetAssignedWallpapers() {
        if (!TryGetSystemWallpaper(out string systemWallpaper)) {
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }

        var paths = new List<string> { systemWallpaper };
        uint count = _desktopManager.GetMonitorDevicePathCount();
        for (uint index = 0; index < count; index++) {
            string monitorId = _desktopManager.GetMonitorDevicePathAt(index);
            if (!string.IsNullOrWhiteSpace(monitorId)) {
                paths.Add(_desktopManager.GetWallpaper(monitorId));
            }
        }

        using RegistryKey? desktops = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops", false);
        foreach (string name in desktops?.GetSubKeyNames() ?? Array.Empty<string>()) {
            using RegistryKey? desktop = desktops!.OpenSubKey(name, false);
            if (desktop?.GetValue("Wallpaper") is string path) {
                paths.Add(path);
            }
        }
        return paths;
    }
}
