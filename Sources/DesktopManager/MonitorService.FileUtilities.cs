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
        string path = WallpaperImageStore.Save(stream);
        WallpaperComApartment.Invoke(() => {
            operation(path);
            PruneStoredWallpapers();
            return true;
        });
    }

    private void PruneStoredWallpapers() {
        try {
            WallpaperImageStore.Prune(GetAssignedWallpapers());
        } catch (Exception ex) {
            // An assignment that cannot be read might still use an older image, so keep them all.
            DesktopManagerDiagnostics.Report($"Stored wallpaper cleanup skipped: {ex.Message}");
        }
    }

    private List<string> GetAssignedWallpapers() {
        var paths = new List<string> { GetSystemWallpaper() };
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
