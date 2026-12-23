using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;

namespace DesktopManager.App;

/// <summary>Thin app controls and timer ownership for the shared workspace recovery engine.</summary>
public sealed partial class WorkspaceRecoveryPanel : UserControl, IDisposable {
    private readonly WorkspaceRecoveryService _service = new();
    private readonly CancellationTokenSource _lifetime = new();
    private string _snapshotPath => WorkspaceRecoverySettings.GetSnapshotPath(ProfileRoot);
    private WorkspaceRecoverySettings _settings = new();
    private DispatcherQueueTimer? _timer;
    private volatile bool _busy;

    /// <summary>Gets whether a layout restore is opening or moving windows.</summary>
    internal bool IsPlacingWindows => _busy;
    internal bool DisplaysChanging => _settling;
    private bool _started;
    private bool _automaticCaptureReady;
    private bool _settingsFailed;
    private bool _catalogFailed;
    internal event Action<Exception>? PreferenceSaveFailed;

    /// <summary>Loads settings without enabling recovery or changing startup registration.</summary>
    public WorkspaceRecoveryPanel() {
        InitializeComponent();
        try {
            // Commands can use approved aliases even when the active workspace cannot load.
            _catalog = WorkspaceCatalog.Load(Root);
        } catch (Exception ex) {
            _catalog = WorkspaceCatalog.Empty;
            _catalogFailed = true;
            CatalogButton.IsEnabled = false;
            ShowStatus("The app catalog could not be loaded. Custom launches are unavailable. " + ex.Message, InfoBarSeverity.Warning);
        }

        try {
            ApplyProfiles(WorkspaceProfiles.Load(Root), persist: false);
        } catch (Exception ex) {
            _settingsFailed = true;
            IsEnabled = false;
            RestoreOnReconnectCheck.IsEnabled = SaveSettingsButton.IsEnabled = false;
            ShowStatus("Recovery settings could not be loaded. The existing file is preserved. " + ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>Starts the optional recovery host once, even when the tab has not been selected.</summary>
    public async void StartRuntime() {
        if (_started || _settingsFailed) { return; }
        _started = true;
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(5);
        _timer.Tick += Timer_Tick;
        _timer.Start();
        if (_settings.RestoreOnStartup && File.Exists(_snapshotPath)) {
            await RestoreAsync(startup: true);
        }
    }

    private void CaptureButton_Click(object sender, RoutedEventArgs e) {
        if (_busy) { return; }
        try {
            var arrangement = DisplayArrangement.Read();
            WindowLayout layout = _service.Capture(CaptureOptions());
            DisplayRecoverySession.Verify(arrangement.Key);
            layout.DisplayLayoutKey = arrangement.Key;
            // Incomplete experimental capture must not erase a previously complete snapshot.
            if (layout.CaptureWarnings.Count != 0 || layout.Windows.Count == 0) {
                ResultsText.Text = string.Join(Environment.NewLine, layout.CaptureWarnings);
                ShowStatus("Capture was incomplete. The previous snapshot was preserved.", InfoBarSeverity.Warning);
                return;
            }
            WorkspaceRecoveryService.Write(_snapshotPath, layout);
            _automaticCaptureReady = layout.Windows.Count > 0;
            RefreshSnapshotStatus();
            ShowStatus($"Captured {layout.Windows.Count} windows and {layout.Desktops.Count} virtual desktops.", InfoBarSeverity.Success);
        } catch (Exception ex) { ShowStatus(ex.Message, InfoBarSeverity.Error); }
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e) {
        if (_busy) { return; }
        try {
            WindowLayoutPlan plan = _service.Plan(WorkspaceRecoveryService.Read(_snapshotPath), VirtualDesktopsCheck.IsChecked == true);
            ResultsText.Text = string.Join(Environment.NewLine, plan.Windows.Select(window => $"{window.Status}: {window.SavedWindow.Title}").Concat(plan.Warnings));
            ShowStatus($"{plan.Windows.Count(window => window.Status == WindowLayoutMatchStatus.Matched)} of {plan.Windows.Count} windows have a unique match. Preview changed no windows.", InfoBarSeverity.Informational);
        } catch (Exception ex) { ShowStatus(ex.Message, InfoBarSeverity.Error); }
    }

    private void InspectDesktopsButton_Click(object sender, RoutedEventArgs e) {
        if (VirtualDesktopsCheck.IsChecked != true) {
            ShowStatus("Select experimental virtual desktop support before inspecting the shell.", InfoBarSeverity.Warning);
            return;
        }
        try {
            using var desktops = new ExperimentalVirtualDesktopService();
            ResultsText.Text = JsonSerializer.Serialize(desktops.GetDesktops(), new JsonSerializerOptions { WriteIndented = true });
            ShowStatus("Live virtual desktop identities and wallpapers inspected. No state was changed.", InfoBarSeverity.Informational);
        } catch (Exception ex) { ShowStatus(ex.Message, InfoBarSeverity.Error); }
    }

    private async void RestoreButton_Click(object sender, RoutedEventArgs e) {
        if (_busy) { return; }
        var dialog = new ContentDialog {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = "Restore this workspace?",
            Content = "Matching windows will be repositioned. Only the selected optional desktop, pin, folder and wallpaper actions will run.",
            PrimaryButtonText = "Restore", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
        };
        SetBusy(true);
        try {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && !_lifetime.IsCancellationRequested) {
                await RestoreAsync(startup: false);
            }
        } catch (Exception ex) { ShowStatus(ex.Message, InfoBarSeverity.Error); }
        finally { SetBusy(false); }
    }

    private async Task RestoreAsync(bool startup) {
        SetBusy(true);
        try {
            WindowLayout layout = WorkspaceRecoveryService.Read(_snapshotPath);
            if (startup && layout.DisplayLayoutKey is { } key) {
                DisplayRecoverySession.Verify(key);
            }
            using var restore = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _restore = restore;
            DisplayStopButton.IsEnabled = true;
            WorkspaceRestoreResult result = await _service.RestoreAsync(layout, new WorkspaceRestoreOptions {
                RestoreVirtualDesktops = startup ? _settings.IncludeVirtualDesktops : VirtualDesktopsCheck.IsChecked == true,
                RestoreApplicationPins = startup ? _settings.RestoreApplicationPins : ApplicationPinsCheck.IsChecked == true,
                ReopenExplorerFolders = startup ? _settings.ReopenExplorerFolders : ReopenExplorerCheck.IsChecked == true,
                RestoreWallpapers = !startup && WallpapersCheck.IsChecked == true
            }, maximumAttempts: 12, cancellationToken: restore.Token);
            _automaticCaptureReady = result.IsComplete && layout.DisplayLayoutKey is { } savedKey &&
                savedKey == DisplayArrangement.Read().Key;
            ResultsText.Text = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
            ShowStatus(_automaticCaptureReady ? "Workspace restored." : result.IsComplete
                ? "Workspace restored. Capture it again to enable periodic capture for these displays."
                : "Recovery is incomplete. Review the results. Periodic capture is paused.",
                _automaticCaptureReady ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        } catch (OperationCanceledException) {
            _automaticCaptureReady = false;
            ShowStatus("Workspace recovery stopped.", InfoBarSeverity.Warning);
        }
        catch (Exception ex) {
            _automaticCaptureReady = false;
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        } finally {
            _restore = null;
            SetBusy(false);
        }
    }

    private void SaveReconnectPreference(object sender, RoutedEventArgs args) {
        if (_busy || _settingsFailed) {
            RestoreOnReconnectCheck.IsChecked = _settings.RestoreOnReconnect;
            return;
        }
        try {
            // Save only this preference. Other workspace options may still have unsaved edits.
            var saved = WorkspaceRecoverySettings.Load(ProfileRoot);
            saved.RestoreOnReconnect = RestoreOnReconnectCheck.IsChecked == true;
            saved.Save(ProfileRoot);
            _settings.RestoreOnReconnect = saved.RestoreOnReconnect;
            DisplaySummary.Text = !saved.RestoreOnReconnect ? "Automatic restore is off." :
                _session.Armed ? "Automatic restore is on for layouts remembered in this session." :
                "Automatic restore is on. Choose Remember layout to start.";
        } catch (Exception ex) {
            RestoreOnReconnectCheck.IsChecked = _settings.RestoreOnReconnect;
            DisplaySummary.Text = ex switch {
                IOException when (ex.HResult & 0xFFFF) is 32 or 33 =>
                    "Could not save automatic restore. The settings file is in use. Try again.",
                JsonException or InvalidDataException =>
                    "Could not save automatic restore. The settings file is invalid. See Diagnostics for details.",
                _ => "Could not save automatic restore. See Diagnostics for details and try again."
            };
            PreferenceSaveFailed?.Invoke(ex);
        }
    }

    private void SaveSettingsButton_Click(object sender, RoutedEventArgs e) {
        if (_busy || _settingsFailed) { return; }
        try {
            var settings = new WorkspaceRecoverySettings {
                RestoreOnStartup = RestoreOnStartupCheck.IsChecked == true,
                RestoreOnReconnect = _settings.RestoreOnReconnect,
                AutoCapture = AutoCaptureCheck.IsChecked == true,
                IncludeVirtualDesktops = VirtualDesktopsCheck.IsChecked == true,
                IncludeExplorerFolders = ExplorerFoldersCheck.IsChecked == true,
                ReopenExplorerFolders = ReopenExplorerCheck.IsChecked == true,
                RestoreApplicationPins = ApplicationPinsCheck.IsChecked == true
            };
            if (settings.RestoreApplicationPins && !settings.IncludeVirtualDesktops) {
                ShowStatus("Application pins also require virtual desktop capture and restoration.", InfoBarSeverity.Warning);
                return;
            }
            settings.Save(ProfileRoot);
            _settings = settings;
            ShowStatus("Recovery settings saved. Startup recovery applies on the next app launch.", InfoBarSeverity.Success);
        } catch (Exception ex) { ShowStatus(ex.Message, InfoBarSeverity.Error); }
    }

    private void Timer_Tick(DispatcherQueueTimer sender, object args) {
        if (_busy || _settling || !_settings.AutoCapture || !_automaticCaptureReady) { return; }
        try {
            // Locked sessions and shutdown can expose an incomplete set of windows.
            DesktopSessionInfo session = new DesktopSessionService().GetCurrentSession();
            if (session.IsLocked != false || session.ConnectState != DesktopSessionConnectState.Active) { return; }
            var arrangement = DisplayArrangement.Read();
            var layout = _service.Capture(new WorkspaceCaptureOptions {
                IncludeVirtualDesktops = _settings.IncludeVirtualDesktops,
                IncludeExplorerFolders = _settings.IncludeExplorerFolders
            });
            DisplayRecoverySession.Verify(arrangement.Key);
            layout.DisplayLayoutKey = arrangement.Key;
            if (!_settling && WorkspaceRecoveryService.TryWriteAutomatic(_snapshotPath, layout)) { RefreshSnapshotStatus(); }
        } catch (Exception ex) { ShowStatus("Periodic capture preserved the previous snapshot. " + ex.Message, InfoBarSeverity.Warning); }
    }

    private WorkspaceCaptureOptions CaptureOptions() => new() {
        IncludeVirtualDesktops = VirtualDesktopsCheck.IsChecked == true,
        IncludeExplorerFolders = ExplorerFoldersCheck.IsChecked == true
    };

    private void RefreshSnapshotStatus() {
        if (!File.Exists(_snapshotPath)) { SnapshotStatusText.Text = "No workspace snapshot saved yet."; return; }
        WindowLayout snapshot = WorkspaceRecoveryService.Read(_snapshotPath);
        SnapshotStatusText.Text = $"Saved {snapshot.CapturedAt?.ToLocalTime():g} · {snapshot.Windows.Count} windows · {snapshot.Desktops.Count} virtual desktops";
    }

    private void SetBusy(bool value) {
        _busy = value;
        ProfileChoice.IsEnabled = ProfileMenu.IsEnabled = PolicyButton.IsEnabled = !value;
        CatalogButton.IsEnabled = !value && !_catalogFailed;
        BackToWorkButton.IsEnabled = RemainingDisplay.IsEnabled = RememberButton.IsEnabled = DisplayRestoreButton.IsEnabled = DisplayPreviewButton.IsEnabled = !value;
        DisplayUndoButton.IsEnabled = !value && _session.CanUndo;
        DisplayStopButton.IsEnabled = value && _restore != null;
        CaptureButton.IsEnabled = PreviewButton.IsEnabled = RestoreButton.IsEnabled = InspectDesktopsButton.IsEnabled = !value;
        RestoreOnReconnectCheck.IsEnabled = SaveSettingsButton.IsEnabled = !value && !_settingsFailed;
    }

    private void ShowStatus(string message, InfoBarSeverity severity) {
        StatusInfo.Message = message; StatusInfo.Severity = severity; StatusInfo.IsOpen = true;
    }

    /// <summary>Stops only this panel's timer and cancels pending startup retries.</summary>
    public void Dispose() {
        _started = false;
        _settleTimer?.Stop();
        _timer?.Stop();
        if (_timer != null) { _timer.Tick -= Timer_Tick; }
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
