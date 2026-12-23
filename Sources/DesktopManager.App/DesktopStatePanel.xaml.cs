using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.ObjectModel;

namespace DesktopManager.App;

/// <summary>
/// Provides cohesive quick controls over DesktopManager's reusable desktop-state services.
/// </summary>
public sealed partial class DesktopStatePanel : UserControl {
    private readonly AudioService _audioService = new();
    private readonly SystemPowerService _powerService = new();
    private readonly DesktopSessionService _sessionService = new();
    private readonly TaskbarService _taskbarService = new();
    private readonly WorkstationProfileService _workstationProfileService = new();
    private readonly PersonalizationService _personalizationService = new();
    private readonly RadioService _radioService = new();
    private readonly ObservableCollection<AudioEndpointInfo> _audioEndpoints = new();
    private readonly ObservableCollection<DesktopRadioInfo> _radios = new();
    private readonly ObservableCollection<string> _workstationProfiles = new();
    private readonly ObservableCollection<string> _personalizationSnapshots = new();
    private KeepAwakeLease? _keepAwakeLease;
    private bool _loading;

    /// <summary>Initializes the desktop-state panel.</summary>
    public DesktopStatePanel() {
        InitializeComponent();
        AudioEndpointsComboBox.ItemsSource = _audioEndpoints;
        RadiosComboBox.ItemsSource = _radios;
        WorkstationProfilesComboBox.ItemsSource = _workstationProfiles;
        PersonalizationSnapshotsComboBox.ItemsSource = _personalizationSnapshots;
        RadioStateComboBox.ItemsSource = new[] { DesktopRadioState.On, DesktopRadioState.Off };
        Loaded += DesktopStatePanel_Loaded;
    }

    private async void DesktopStatePanel_Loaded(object sender, RoutedEventArgs e) {
        await RefreshAllAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) {
        await RefreshAllAsync();
    }

    private async Task<bool> RefreshAllAsync() {
        if (_loading) {
            return true;
        }

        _loading = true;
        try {
            SystemPowerStatus power = _powerService.GetStatus();
            DesktopSessionInfo session = _sessionService.GetCurrentSession();
            string source = !power.HasBattery ? "Running on mains power" : $"{power.PowerLineState switch { PowerLineState.Online => "Plugged in", PowerLineState.Offline => "On battery", _ => "Power source unknown" }}, {power.BatteryPercent?.ToString() ?? "unknown"}% charged";
            SystemStateText.Text = $"Signed in as {session.UserName}. {source}.";

            ReplaceItems(_audioEndpoints, _audioService.GetEndpoints(AudioDataFlow.All, AudioEndpointState.Active));
            if (_audioEndpoints.Count > 0 && AudioEndpointsComboBox.SelectedItem == null) {
                AudioEndpointsComboBox.SelectedIndex = 0;
            }

            ReplaceItems(_radios, await _radioService.GetRadiosAsync());
            if (_radios.Count > 0 && RadiosComboBox.SelectedItem == null) {
                RadiosComboBox.SelectedIndex = 0;
            }

            ReplaceItems(_workstationProfiles, WorkstationProfileStore.List());
            ReplaceItems(_personalizationSnapshots, PersonalizationStateStore.ListSnapshots());
            TaskbarAutoHideSwitch.IsOn = _taskbarService.GetTaskbarAutoHide();
            StatusInfo.IsOpen = false;
            return true;
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
            return false;
        } finally {
            _loading = false;
        }
    }

    private void AudioEndpointsComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) {
        if (AudioEndpointsComboBox.SelectedItem is not AudioEndpointInfo endpoint) {
            return;
        }

        AudioVolumeSlider.Value = endpoint.VolumePercent ?? 0;
        AudioMutedSwitch.IsOn = endpoint.IsMuted == true;
        ConsoleRoleCheckBox.IsChecked = endpoint.DefaultRoles.Contains(AudioRole.Console);
        MultimediaRoleCheckBox.IsChecked = endpoint.DefaultRoles.Contains(AudioRole.Multimedia);
        CommunicationsRoleCheckBox.IsChecked = endpoint.DefaultRoles.Contains(AudioRole.Communications);
    }

    private async void ApplyAudioButton_Click(object sender, RoutedEventArgs e) {
        if (AudioEndpointsComboBox.SelectedItem is not AudioEndpointInfo endpoint) {
            ShowStatus("Choose a sound device first.", InfoBarSeverity.Warning);
            return;
        }

        try {
            _audioService.SetEndpointVolume(endpoint.Id, (float)AudioVolumeSlider.Value);
            _audioService.SetEndpointMute(endpoint.Id, AudioMutedSwitch.IsOn);
            AudioRole[] roles = GetSelectedAudioRoles();
            if (roles.Length > 0) {
                _audioService.SetDefaultAudioDevice(endpoint.Id, roles);
            }
            if (await RefreshAllAsync()) {
                ShowStatus($"Updated {endpoint.Name}.", InfoBarSeverity.Success);
            }
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void KeepAwakeSwitch_Toggled(object sender, RoutedEventArgs e) {
        if (_loading) {
            return;
        }

        try {
            _keepAwakeLease?.Dispose();
            _keepAwakeLease = KeepAwakeSwitch.IsOn
                ? _powerService.CreateKeepAwakeLease(KeepAwakeOptions.System | KeepAwakeOptions.Display)
                : null;
            ShowStatus(KeepAwakeSwitch.IsOn ? "This PC and its displays stay awake." : "This PC can sleep again.", InfoBarSeverity.Success);
        } catch (Exception ex) {
            KeepAwakeSwitch.IsOn = false;
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void LockSessionButton_Click(object sender, RoutedEventArgs e) {
        try {
            if (await ConfirmAsync("Lock this PC?", "You will need to sign in again.")) {
                _powerService.LockWorkstation();
            }
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void SaveWorkstationProfileButton_Click(object sender, RoutedEventArgs e) {
        string name = WorkstationProfileNameBox.Text.Trim();
        await RunOperationAsync(async () => {
            WorkstationProfile profile = _workstationProfileService.CaptureProfile();
            WorkstationProfileStore.Save(name, profile);
            await RefreshAllAsync();
        }, $"Saved PC profile '{name}'.");
    }

    private async void ApplyWorkstationProfileButton_Click(object sender, RoutedEventArgs e) {
        string? name = WorkstationProfilesComboBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(name)) {
            ShowStatus("Select a PC profile first.", InfoBarSeverity.Warning);
            return;
        }

        if (!await ConfirmAsync("Apply PC profile?", $"Change displays, sound, taskbar and appearance to '{name}'?")) {
            return;
        }

        try {
            WorkstationProfileApplyResult result = await Task.Run(() => _workstationProfileService.ApplyProfile(name));
            string warnings = result.Warnings.Count == 0
                ? string.Empty
                : $" Warnings: {string.Join(" ", result.Warnings)}";
            if (result.RestartRequired && string.IsNullOrWhiteSpace(result.Error)) {
                ShowStatus($"Workstation profile '{name}' requires a system restart to complete.{warnings}", InfoBarSeverity.Warning);
                return;
            }
            if (!result.Succeeded) {
                string error = string.IsNullOrWhiteSpace(result.Error) ? "The operation failed without an error message." : result.Error;
                string rollback = result.RolledBack ? " Previous desktop state was restored." : string.Empty;
                string restart = result.RestartRequired ? " Display changes also require a system restart." : string.Empty;
                ShowStatus($"Could not apply PC profile '{name}': {error}{rollback}{restart}{warnings}", InfoBarSeverity.Error);
                return;
            }

            ShowStatus(
                $"Applied PC profile '{name}'.{warnings}",
                result.Warnings.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void DeleteWorkstationProfileButton_Click(object sender, RoutedEventArgs e) {
        string? name = WorkstationProfilesComboBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(name) || !await ConfirmAsync("Delete PC profile?", $"Delete '{name}'?")) {
            return;
        }

        await RunOperationAsync(async () => {
            WorkstationProfileStore.Delete(name);
            await RefreshAllAsync();
        }, $"Deleted PC profile '{name}'.");
    }

    private void ApplyTaskbarButton_Click(object sender, RoutedEventArgs e) {
        try {
            _taskbarService.SetTaskbarAutoHide(TaskbarAutoHideSwitch.IsOn);
            ShowStatus("Updated taskbar auto-hide.", InfoBarSeverity.Success);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void SavePersonalizationButton_Click(object sender, RoutedEventArgs e) {
        string name = PersonalizationNameBox.Text.Trim();
        await RunOperationAsync(async () => {
            PersonalizationStateStore.SaveSnapshot(name, _personalizationService.CaptureSnapshot());
            await RefreshAllAsync();
        }, $"Saved saved appearance '{name}'.");
    }

    private async void RestorePersonalizationButton_Click(object sender, RoutedEventArgs e) {
        string? name = PersonalizationSnapshotsComboBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(name) || !await ConfirmAsync("Restore this appearance?", $"Restore the settings in '{name}'?")) {
            return;
        }

        await RunOperationAsync(
            () => Task.Run(() => _personalizationService.Restore(
                PersonalizationStateStore.LoadSnapshot(name),
                restoreMachinePolicies: false)),
            $"Restored saved appearance '{name}'.");
    }

    private async void DeletePersonalizationButton_Click(object sender, RoutedEventArgs e) {
        string? name = PersonalizationSnapshotsComboBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(name) || !await ConfirmAsync("Delete saved appearance?", $"Delete '{name}'?")) {
            return;
        }

        await RunOperationAsync(async () => {
            PersonalizationStateStore.DeleteSnapshot(name);
            await RefreshAllAsync();
        }, $"Deleted saved appearance '{name}'.");
    }

    private void RadiosComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) {
        if (RadiosComboBox.SelectedItem is DesktopRadioInfo radio) {
            RadioStateComboBox.SelectedItem = radio.State == DesktopRadioState.On ? DesktopRadioState.On : DesktopRadioState.Off;
        }
    }

    private async void ApplyRadioButton_Click(object sender, RoutedEventArgs e) {
        if (RadiosComboBox.SelectedItem is not DesktopRadioInfo radio || RadioStateComboBox.SelectedItem is not DesktopRadioState state) {
            ShowStatus("Choose a device and whether to turn it on or off.", InfoBarSeverity.Warning);
            return;
        }

        try {
            IReadOnlyList<DesktopRadioSetResult> results = await _radioService.SetRadioStateAsync(radio.Kind, state, radio.Name);
            await RefreshAllAsync();
            DesktopRadioSetResult[] failed = results.Where(result => !result.Applied).ToArray();
            if (failed.Length > 0) {
                string details = string.Join(", ", failed.Select(result =>
                    $"{result.Radio.Name}: access {result.AccessStatus}, effective {result.Radio.State}"));
                ShowStatus($"Windows did not make the change. {details}", InfoBarSeverity.Error);
                return;
            }

            ShowStatus($"Set {radio.Name} to {state}.", InfoBarSeverity.Success);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void GetAirplaneModeButton_Click(object sender, RoutedEventArgs e) {
        RunExperimentalAirplaneOperation(service => service.GetState());
    }

    private void EnableAirplaneModeButton_Click(object sender, RoutedEventArgs e) {
        RunExperimentalAirplaneOperation(service => service.SetState(AirplaneModeState.Enabled));
    }

    private void DisableAirplaneModeButton_Click(object sender, RoutedEventArgs e) {
        RunExperimentalAirplaneOperation(service => service.SetState(AirplaneModeState.Disabled));
    }

    private void RunExperimentalAirplaneOperation(Func<ExperimentalAirplaneModeService, AirplaneModeState> operation) {
        if (ExperimentalAirplaneAcknowledgement.IsChecked != true) {
            ShowStatus("Select Use the experimental control first.", InfoBarSeverity.Warning);
            return;
        }

        try {
            AirplaneModeState state = operation(new ExperimentalAirplaneModeService());
            AirplaneModeStateText.Text = $"Airplane mode: {state}";
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private sealed record WindowChoice(IntPtr Handle, uint ProcessId, string Title) {
        public override string ToString() => Title;
    }

    private sealed record DesktopOption(Guid Id, string Name) {
        public override string ToString() => Name;
    }

    private void ListDesktopWindows(object? sender, object e) {
        try {
            var selected = DesktopWindowChoice.SelectedItem as WindowChoice;
            // Windows on other desktops are cloaked.
            var windows = new WindowManager().GetWindows(new WindowQueryOptions {
                IncludeHidden = false, IncludeCloaked = true, IncludeOwned = false, IncludeEmptyTitles = false
            }).Where(window => window.ProcessId != Environment.ProcessId)
                .Select(window => new WindowChoice(window.Handle, window.ProcessId, window.Title)).OrderBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
            DesktopWindowChoice.ItemsSource = windows;
            DesktopWindowChoice.SelectedItem = windows.FirstOrDefault(window => window.Handle == selected?.Handle);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void ShowWindowDesktop(object sender, SelectionChangedEventArgs e) {
        if (DesktopWindowChoice.SelectedItem is not WindowChoice window) {
            return;
        }
        try {
            using var shell = new ExperimentalVirtualDesktopService();
            var desktops = shell.GetDesktops().Select(desktop => new DesktopOption(desktop.Id,
                string.IsNullOrWhiteSpace(desktop.Name) ? $"Desktop {desktop.Index}" : desktop.Name)).ToArray();
            DesktopChoice.ItemsSource = desktops;
            using var service = new VirtualDesktopService();
            Guid current = service.GetWindowDesktopId(window.Handle);
            DesktopChoice.SelectedItem = desktops.FirstOrDefault(desktop => desktop.Id == current);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private void MoveToDesktop(object sender, RoutedEventArgs e) {
        if (DesktopWindowChoice.SelectedItem is not WindowChoice window || DesktopChoice.SelectedItem is not DesktopOption desktop) {
            ShowStatus("Choose a window and a desktop first.", InfoBarSeverity.Warning);
            return;
        }
        try {
            // Windows can reuse the handle of a window that closed.
            if (new WindowManager().GetWindow(window.Handle, includeHidden: false, includeCloaked: true)?.ProcessId != window.ProcessId) {
                DesktopWindowChoice.SelectedItem = null;
                ListDesktopWindows(null, e);
                ShowStatus($"“{window.Title}” was closed. Choose a window again.", InfoBarSeverity.Warning);
                return;
            }
            using var shell = new ExperimentalVirtualDesktopService();
            shell.RestoreWindow(new WindowPosition { VirtualDesktopId = desktop.Id }, window.Handle);
            ShowStatus($"Moved “{window.Title}” to {desktop.Name}.", InfoBarSeverity.Success);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private AudioRole[] GetSelectedAudioRoles() {
        var roles = new List<AudioRole>(3);
        if (ConsoleRoleCheckBox.IsChecked == true) roles.Add(AudioRole.Console);
        if (MultimediaRoleCheckBox.IsChecked == true) roles.Add(AudioRole.Multimedia);
        if (CommunicationsRoleCheckBox.IsChecked == true) roles.Add(AudioRole.Communications);
        return roles.ToArray();
    }

    private async Task RunOperationAsync(Func<Task> operation, string successMessage) {
        try {
            await operation();
            ShowStatus(successMessage, InfoBarSeverity.Success);
        } catch (Exception ex) {
            ShowStatus(ex.Message, InfoBarSeverity.Error);
        }
    }

    private async Task<bool> ConfirmAsync(string title, string message) {
        var dialog = new ContentDialog {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = message,
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void ShowStatus(string message, InfoBarSeverity severity) {
        StatusInfo.Message = message;
        StatusInfo.Severity = severity;
        StatusInfo.IsOpen = true;
    }

    private static void ReplaceItems<T>(ObservableCollection<T> destination, IEnumerable<T> source) {
        destination.Clear();
        foreach (T item in source) {
            destination.Add(item);
        }
    }
}
