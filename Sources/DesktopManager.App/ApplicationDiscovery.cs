using Microsoft.Win32;
using System.Diagnostics;

namespace DesktopManager.App;

// Discovery provides suggestions only. Approval always requires a user-selected path.
internal static class ApplicationDiscovery {
    internal static string[] Read(CancellationToken token) {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Include(string? value) {
            if (string.IsNullOrWhiteSpace(value)) { return; }
            try {
                string path = WorkspaceApplication.LocalPath(value.Trim().Trim('"'));
                if (!string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && WorkspaceApplication.Available(path)) {
                    paths.Add(path);
                }
            } catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) {
                // App Paths can point to removed, packaged or remote installations.
            }
        }
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine }) {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 }) {
                try {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var apps = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                    if (apps == null) { continue; }
                    foreach (var name in apps.GetSubKeyNames()) {
                        token.ThrowIfCancellationRequested();
                        using var key = apps.OpenSubKey(name);
                        Include(key?.GetValue(null) as string);
                    }
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
                    // Continue with the remaining registry views and running apps.
                }
            }
        }

        using var current = Process.GetCurrentProcess();
        int session = current.SessionId;
        var processes = Process.GetProcesses();
        try {
            foreach (var process in processes) {
                token.ThrowIfCancellationRequested();
                try {
                    if (process.SessionId == session && process.MainWindowHandle != 0) { Include(process.MainModule?.FileName); }
                } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) {
                    // The window closed or another account owns the process.
                }
            }
        } finally {
            foreach (var process in processes) { process.Dispose(); }
        }
        return paths.OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
