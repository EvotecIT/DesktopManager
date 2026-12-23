using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.ObjectModel;

namespace DesktopManager.App;

/// <summary>
/// Main DesktopManager window.
/// </summary>
public sealed partial class MainWindow : Window {
    private readonly string _profilePath;
    private readonly HotkeyProfileRuntime _runtime = new();
    private readonly ObservableCollection<RuntimeLogEntry> _logEntries = new();
    private readonly ObservableCollection<MonitorAdvancedColorOption> _advancedColorOptions = new();
    private readonly WindowLayoutRuleExecutor _layoutRuleExecutor = new();
    private readonly Dictionary<string, HotkeyRun> _lastHotkeyRuns = new();
    private readonly global::DesktopManager.Monitors _monitors = new();
    private HotkeyProfile _profile = HotkeyProfileDefaults.CreateDefaultProfile();
    private string? _profileLoadError;
    private bool _loadingProfile = true;
    private bool _startupRulesApplied;
    private bool _hotkeysStarted;

    internal HotkeyProfile Profile => _profile;
    internal IReadOnlyList<DisplayTile> Displays => _displays;

    /// <summary>
    /// Initializes the main window and loads the saved profile.
    /// </summary>
    public MainWindow() {
        InitializeComponent();

        Title = "DesktopManager";
        _profilePath = App.WorkspaceDirectory == null ? HotkeyProfileStore.GetDefaultProfilePath() :
            Path.Combine(App.WorkspaceDirectory, "hotkeys.json");
        ActionLogList.ItemsSource = _logEntries;
        AdvancedColorList.ItemsSource = _advancedColorOptions;
        ThemeChoice.ItemsSource = new[] { "Same as Windows", "Light", "Dark" };
        HotkeysView.Initialize(this);
        RulesView.Initialize(this);
        _runtime.StatusChanged += Runtime_StatusChanged;
        _runtime.Executed += Runtime_Executed;
        Closed += MainWindow_Closed;
        string accountProfile = HotkeyProfileStore.GetDefaultProfilePath();
        bool leavesAccountSettings = App.IsPortable && App.ExplicitWorkspace == null && !File.Exists(_profilePath) && File.Exists(accountProfile);
        LoadProfileRecoverably();
        InitializeTray();
        LoadProfileIntoView();
        StartRuntime();
        _targetTimer = DispatcherQueue.CreateTimer();
        InitializeShell();
        if (App.PortableError != null) {
            AddLog(App.PortableError, true);
            ShowProblem("Portable settings are unavailable", App.PortableError);
        }
        if (leavesAccountSettings) {
            ShowProblem("This portable copy starts with new settings",
                $"Your earlier hotkeys and rules are still in {accountProfile}. To use them, exit, delete {PortableData.MarkerFileName} next to the app and start it again.");
        }
        WorkspacePanel.PreferenceSaveFailed += error => {
            LastSettingsError.Text = $"Last automatic restore settings error   {error.Message}";
            LastSettingsError.Visibility = Visibility.Visible;
        };
        WorkspacePanel.OwnerHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        WorkspacePanel.StyleEditor = StyleConfirmation;
        WorkspacePanel.StartRuntime();
        UpdateOpenRules();
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e) => ReloadProfile();

    private void ReloadProfile() {
        LoadProfileRecoverably();
        LoadProfileIntoView();
        StartRuntime();
        UpdateOpenRules();
        if (_profileLoadError == null) {
            AddLog("Settings reloaded.");
        }
    }

    private void EnabledSwitch_Toggled(object sender, RoutedEventArgs e) {
        if (!_loadingProfile) {
            TrySetHotkeysEnabled(EnabledSwitch.IsOn);
        }
    }

    private void StartWithWindowsSwitch_Toggled(object sender, RoutedEventArgs e) {
        if (_loadingProfile) {
            return;
        }
        bool on = StartWithWindowsSwitch.IsOn;
        try {
            string? previous = StartupRegistrationService.GetRegisteredCommand();
            if (_profileLoadError == null) {
                StartupRegistrationService.SetEnabled(on);
            }
            if (!TryEditProfile(profile => profile.StartWithWindows = on,
                on ? "DesktopManager starts when you sign in." : "DesktopManager no longer starts when you sign in.") && _profileLoadError == null) {
                StartupRegistrationService.Restore(previous);
                LoadProfileIntoView();
            }
        } catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) {
            AddLog($"Windows did not save the startup setting. {ex.Message}", true);
            LoadProfileIntoView();
        }
    }

    private void MinimizeToTraySwitch_Toggled(object sender, RoutedEventArgs e) {
        if (!_loadingProfile) {
            bool on = MinimizeToTraySwitch.IsOn;
            TryEditProfile(profile => profile.MinimizeToTray = on,
                on ? "Closing the window keeps DesktopManager in the tray." : "Closing the window exits DesktopManager.");
        }
    }

    private void ApplyRulesOnStartupSwitch_Toggled(object sender, RoutedEventArgs e) {
        if (!_loadingProfile) {
            bool on = ApplyRulesOnStartupSwitch.IsOn;
            TryEditProfile(profile => profile.ApplyRulesOnStartup = on,
                on ? "Window rules run when DesktopManager starts." : "Window rules do not run when DesktopManager starts.");
        }
    }

    private void ThemeChoice_SelectionChanged(object sender, SelectionChangedEventArgs e) {
        if (!_loadingProfile && ThemeChoice.SelectedIndex >= 0) {
            string theme = ThemeChoice.SelectedIndex switch { 1 => AppThemes.Light, 2 => AppThemes.Dark, _ => AppThemes.System };
            TryEditProfile(profile => profile.Theme = theme, "Changed the app colors.");
        }
    }

    private void ApplyRulesButton_Click(object sender, RoutedEventArgs e) => ApplyRulesNow();

    private void RefreshHdrButton_Click(object sender, RoutedEventArgs e) => RefreshAdvancedColorStatus();

    private void EnableHdrButton_Click(object sender, RoutedEventArgs e) => SetSelectedHdr(enabled: true);

    private void DisableHdrButton_Click(object sender, RoutedEventArgs e) => SetSelectedHdr(enabled: false);

    /// <summary>
    /// Saves an edited copy first and only then uses it, so a failed save leaves the running profile unchanged.
    /// </summary>
    internal bool TryEditProfile(Action<HotkeyProfile> edit, string message) {
        if (_profileLoadError != null) {
            AddLog("Fix the settings file and reload it before making changes.", true);
            LoadProfileIntoView();
            return false;
        }
        HotkeyProfile updated = HotkeyProfileStore.Clone(_profile);
        try {
            edit(updated);
            // One bad entry turns every hotkey and rule off, so never save a change that causes that.
            var check = HotkeyProfileValidator.Validate(updated);
            if (!check.IsValid && HotkeyProfileValidator.Validate(_profile).IsValid) {
                throw new InvalidOperationException(string.Join(" ", check.Errors));
            }
            HotkeyProfileStore.Save(_profilePath, updated);
        } catch (Exception ex) {
            AddLog($"Could not save the change. {ex.Message}", true);
            LoadProfileIntoView();
            ShowProblem("The change was not saved", ex.Message);
            return false;
        }
        _profile = updated;
        LoadProfileIntoView();
        StartRuntime();
        UpdateOpenRules();
        AddLog(message);
        return true;
    }

    private void LoadProfileIntoView() {
        _loadingProfile = true;
        try {
            EnabledSwitch.IsOn = _profile.Enabled;
            StartWithWindowsSwitch.IsOn = _profile.StartWithWindows && StartupRegistrationService.IsEnabled();
            MinimizeToTraySwitch.IsOn = _profile.MinimizeToTray;
            ApplyRulesOnStartupSwitch.IsOn = _profile.ApplyRulesOnStartup;
            ThemeChoice.SelectedIndex = _profile.Theme switch { AppThemes.Light => 1, AppThemes.Dark => 2, _ => 0 };
            ProfilePathText.Text = _profilePath;
            ShowCycleDisplay();
        } finally {
            _loadingProfile = false;
        }
        ApplyTheme();
        HotkeysView.Refresh();
        RulesView.Refresh();
        RefreshRuleSummary();
        RefreshProfileWarnings();
    }

    private void RefreshProfileWarnings() {
        List<string> messages = HotkeyProfileValidator.Validate(_profile).Errors.ToList();
        if (_profileLoadError != null) {
            messages.Insert(0, _profileLoadError);
        }
        ValidationInfo.IsOpen = false;
        if (messages.Count > 0) {
            ShowProblem("Hotkeys and rules are off until this is fixed", string.Join(" ", messages));
        }
    }

    private void ShowProblem(string title, string message) {
        ValidationInfo.Title = title;
        ValidationInfo.Message = message;
        ValidationInfo.IsOpen = true;
    }

    private void StartRuntime() {
        _hotkeysStarted = false;
        _runtime.SkipDisplays(_profile.SkippedDisplays);
        if (_profileLoadError != null || !HotkeyProfileValidator.Validate(_profile).IsValid) {
            RuntimeStatusText.Text = "Off until the settings are fixed.";
            _runtime.Stop();
            UpdateTrayTooltip();
            return;
        }

        try {
            _runtime.Start(_profile);
            int expected = _profile.Functions.Count(function => function.Enabled);
            _hotkeysStarted = _profile.Enabled && _runtime.RegisteredCount == expected;
            RuntimeStatusText.Text = _profile.Enabled ? $"{_runtime.RegisteredCount} of {expected} shortcuts are ready." : "Paused.";
            if (_profile.ApplyRulesOnStartup && !_startupRulesApplied) {
                _startupRulesApplied = true;
                ApplyLayoutRules(addDetailsToLog: false);
            }
        } catch (Exception ex) {
            RuntimeStatusText.Text = $"Hotkeys could not start. {ex.Message}";
        }
        UpdateTrayTooltip();
    }

    private void LoadProfileRecoverably() {
        try {
            _profile = HotkeyProfileStore.LoadOrCreate(_profilePath);
            _profileLoadError = null;
        } catch (Exception ex) {
            _profile = HotkeyProfileDefaults.CreateDefaultProfile();
            _profile.Enabled = false;
            _profile.ProfileName = "Recovery";
            _profileLoadError = $"The settings file could not be read. Fix or replace {_profilePath}, then select Reload settings. {ex.Message}";
            AddLog(_profileLoadError, true);
        }
    }

    private void Runtime_StatusChanged(object? sender, string message) {
        DispatcherQueue.TryEnqueue(() => {
            UpdateTrayTooltip();
            AddLog(message, true);
        });
    }

    private void Runtime_Executed(HotkeyRun run) {
        DispatcherQueue.TryEnqueue(() => {
            if (!_exitRequested) {
                _lastHotkeyRuns[run.Function.Id] = run;
                AddLog(run.Message, run.Error != null);
                HotkeysView.ShowLastRun();
            }
        });
    }

    internal string DescribeLastRun(HotkeyFunctionDefinition function) => _lastHotkeyRuns.TryGetValue(function.Id, out var run)
        ? $"{run.Time:t} · {(run.Error == null ? $"Placed “{run.WindowTitle}”." : run.Error)}" : "Not used since DesktopManager started.";

    internal void TryHotkey(HotkeyFunctionDefinition function) {
        CaptureTarget();
        if (LiveTarget() is not { } window) {
            AddLog("Use the window you want to move, then come back and select Try it.", true);
            return;
        }
        _runtime.Execute(function, window.Handle);
    }

    internal void Report(string message, bool warning) {
        AddLog(message, warning);
        if (warning) {
            ShowProblem("Check this first", message);
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args) {
        StopOpenRules();
        HotkeysView.CancelRecording();
        DisposeShell();
        WorkspacePanel.Dispose();
        _runtime.Dispose();
        try {
            RestoreLayoutOnExit();
        } catch (Exception) {
            // Exit must finish. Windows display settings can still change the layout.
        }
        DisposeTray();
    }

    private void ApplyLayoutRules(bool addDetailsToLog) {
        try {
            WindowLayoutRuleExecutionResult result = _layoutRuleExecutor.ApplyRules(_profile.Layouts);
            RulesView.Refresh();
            if (addDetailsToLog) {
                foreach (string message in result.Messages.Take(10)) {
                    AddLog(message);
                }
            }
            AddLog(result.ToStatusMessage(), result.Failed > 0);
        } catch (Exception ex) {
            AddLog($"Window rules could not run. {ex.Message}", true);
        }
    }

    private bool ToggleHotkeysFromTray() => TrySetHotkeysEnabled(!_profile.Enabled);

    private bool TrySetHotkeysEnabled(bool enabled) =>
        TryEditProfile(profile => profile.Enabled = enabled, enabled ? "Hotkeys are on." : "Hotkeys are paused.");

    private void UpdateTrayTooltip() {
        RefreshStatus();
        UpdateTrayTooltip(RuntimeStatusSummary.FormatTrayTooltip(
            _profile.Enabled,
            _runtime.RegisteredCount,
            _profile.Layouts?.Count ?? 0,
            _profile.Layouts?.Sum(layout => layout?.Rules?.Count ?? 0) ?? 0,
            _profile.ProfileName));
    }

    private void AddLog(string message) => AddLog(message, false);

    private void AddLog(string message, bool isWarning) {
        ActivityText.Text = message;
        ToolTipService.SetToolTip(ActivityText, message);
        _logEntries.Insert(0, new RuntimeLogEntry(DateTimeOffset.Now, message, isWarning));
        while (_logEntries.Count > 100) {
            _logEntries.RemoveAt(_logEntries.Count - 1);
        }
    }

    private void RefreshRuleSummary() {
        int active = RuleOptions.Count(rule => rule.LayoutEnabled && rule.IsEnabled);
        RuleSummary.Text = active == 0 ? "No active window rules" : active == 1 ? "1 active window rule" : $"{active} active window rules";
    }

    private void OpenLogFolder(object sender, RoutedEventArgs e) {
        try {
            string folder = HotkeyDiagnosticsWriter.GetDiagnosticDirectory();
            Directory.CreateDirectory(folder);
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        } catch (Exception ex) {
            AddLog($"Could not open the log folder. {ex.Message}", true);
        }
    }

    private void RefreshAdvancedColorStatus() {
        _advancedColorOptions.Clear();

        foreach (global::DesktopManager.Monitor monitor in _monitors.GetMonitors(connectedOnly: true, refresh: true).OrderBy(monitor => monitor.Index)) {
            try {
                var tile = _displays.FirstOrDefault(display => display.Item.Monitor.DeviceId == monitor.DeviceId);
                _advancedColorOptions.Add(new MonitorAdvancedColorOption(_monitors.GetMonitorAdvancedColor(monitor.DeviceId),
                    tile == null ? monitor.DeviceName : $"Display {tile.Number} · {tile.Label}"));
            } catch (Exception ex) {
                AddLog($"Could not read HDR for display {monitor.Index}. {ex.Message}", true);
            }
        }

        if (_advancedColorOptions.Count > 0 && AdvancedColorList.SelectedIndex < 0) {
            AdvancedColorList.SelectedIndex = 0;
        }
    }

    private void SetSelectedHdr(bool enabled) {
        if (AdvancedColorList.SelectedItem is not MonitorAdvancedColorOption option) {
            AddLog("Select a display first.");
            return;
        }

        if (!option.CanToggleHdr) {
            AddLog($"{option.DisplayName} does not support HDR.", true);
            return;
        }

        try {
            _monitors.SetMonitorHdr(option.DeviceId, enabled);
            AddLog(enabled ? $"Turned on HDR for {option.DisplayName}." : $"Turned off HDR for {option.DisplayName}.");
            RefreshAdvancedColorStatus();
        } catch (Exception ex) {
            AddLog($"Could not change HDR for {option.DisplayName}. {ex.Message}", true);
        }
    }
}
