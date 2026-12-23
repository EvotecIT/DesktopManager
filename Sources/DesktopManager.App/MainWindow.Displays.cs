using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private IReadOnlyList<DisplayTile> _displays = Array.Empty<DisplayTile>();
    private DisplayTile? _selectedDisplay;
    private (DisplayTile Tile, int X, int Y)? _proposal;
    private DisplayTile[]? _unconfirmedLayout;
    private (string DeviceName, int Left, int Top) _unconfirmedMove;

    private void DetectDisplays(object sender, RoutedEventArgs args) {
        try {
            _displays = DisplayTile.Read(_monitors);
            SelectDisplay(_displays.FirstOrDefault(d => d.Item.Monitor.DeviceId == _selectedDisplay?.Item.Monitor.DeviceId)
                ?? _displays.FirstOrDefault(d => d.Item.Monitor.IsPrimary) ?? _displays.FirstOrDefault());
            if (_external == null) {
                WindowTarget.Text = "Activate another window first.";
            }
            ActivityText.Text = _displays.Count == 1 ? "1 display connected" : $"{_displays.Count} displays connected";
        } catch (Exception ex) {
            _displays = Array.Empty<DisplayTile>();
            SelectDisplay(null);
            AddLog($"Display detection failed. {ex.Message}", true);
        }
        if (_navigation.Count > 0) {
            RefreshAdvancedColorStatus();
            HotkeysView.Refresh();
            RulesView.Refresh();
        }
    }

    private void SelectDisplay(DisplayTile? tile) {
        if (_proposal != null) {
            ActivityText.Text = "Display preview cleared.";
        }
        if (tile != null) {
            tile = _displays.FirstOrDefault(d => d.Number == tile.Number);
        }
        _selectedDisplay = tile;
        _proposal = null;
        CommitLayout.IsEnabled = false;
        DisplayCanvas.Show(_displays, tile);
        DisplayNumber.Text = tile?.Number.ToString() ?? "–";
        DisplayNameText.Text = tile?.Label ?? "No display selected";
        DisplayResolution.Text = tile?.Resolution ?? "";
        DisplayDetails.Text = "";
        bool loading = _loadingProfile;
        _loadingProfile = true;
        ShowCycleDisplay();
        _loadingProfile = loading;
        if (tile != null) {
            DisplayBadge.Background = DisplayMap.Accent(tile);
            var monitor = tile.Item.Monitor;
            string rate = tile.Hertz > 1 ? $"{tile.Hertz} Hz" : "Unknown";
            DisplayDetails.Text = $"Position       {tile.Position}\nScale           {tile.ScaleText}\nRefresh        {rate}\nDevice         {monitor.DeviceName}\nPrimary        {(monitor.IsPrimary ? "Yes" : "No")}";
        }
    }

    private void ShowCycleDisplay() {
        CycleDisplaySwitch.IsEnabled = _selectedDisplay != null && _displays.Count > 1;
        CycleDisplaySwitch.IsOn = _selectedDisplay is not { } tile ||
            !_profile.SkippedDisplays.Contains(tile.Item.Identity.StableKey, StringComparer.OrdinalIgnoreCase);
    }

    private void CycleDisplaySwitch_Toggled(object sender, RoutedEventArgs args) {
        if (_loadingProfile || _selectedDisplay is not { } tile) {
            return;
        }
        bool include = CycleDisplaySwitch.IsOn;
        string key = tile.Item.Identity.StableKey;
        TryEditProfile(profile => {
            profile.SkippedDisplays.RemoveAll(item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase));
            if (!include) {
                profile.SkippedDisplays.Add(key);
            }
        }, include ? $"Next and previous display include {tile.Label}." : $"Next and previous display skip {tile.Label}.");
    }

    private void ProposePosition(DisplayTile tile, int x, int y) {
        // A second drag starts from the preview, but must validate against the detected display.
        tile = _displays.Single(d => d.Number == tile.Number);
        SelectDisplay(tile);
        if (tile.Item.Monitor.IsPrimary || string.IsNullOrEmpty(tile.Item.Monitor.DeviceId)) {
            AddLog("Choose a secondary display with a stable identity.");
            return;
        }
        int snap = Math.Max(32, tile.Width / 15);
        var others = _displays.Where(d => d != tile).Select(d => d.Bounds).ToArray();
        if (DisplayDocking.Attach(others, new MonitorPosition(x, y, x + tile.Width, y + tile.Height), snap) is not { } position) {
            AddLog(SeparatedMessage, true);
            return;
        }
        (x, y) = (position.Left, position.Top);
        var preview = tile with { Bounds = new MonitorPosition(x, y, x + tile.Width, y + tile.Height) };
        DisplayCanvas.Show(_displays.Select(d => d == tile ? preview : d).ToArray(), preview);
        _proposal = (tile, x, y);
        CommitLayout.IsEnabled = true;
        ActivityText.Text = $"Preview • {tile.Label} at {x}, {y}. Apply or reset this change.";
    }

    private async void CommitPosition(object sender, RoutedEventArgs args) {
        if (_proposal is not { } proposal || !await Confirm("Apply display position?",
            $"Move {proposal.Tile.Label} to {proposal.X}, {proposal.Y} in Windows display settings?", "Apply")) {
            return;
        }
        string result;
        bool failed = false;
        try {
            var before = DisplayTile.Read(_monitors).ToArray();
            var current = ValidatePosition(before, proposal.Tile, proposal.X, proposal.Y);
            // If an earlier restore failed, this still holds the last layout that was confirmed.
            _unconfirmedLayout ??= before;
            // The others keep their positions, so send the whole arrangement at once.
            var applied = MoveDisplays(before.Select(d => (d.Item.Monitor.DeviceName, d == current ? proposal.X : d.Bounds.Left, d == current ? proposal.Y : d.Bounds.Top)));
            _unconfirmedMove = (current.Item.Monitor.DeviceName, proposal.X, proposal.Y);
            DetectDisplays(this, args);
            if (applied.RestartRequired) {
                _unconfirmedLayout = null;
                AddLog($"Restart Windows to finish moving {current.Label} to {proposal.X}, {proposal.Y}.");
                return;
            }
            if (await KeepLayout()) {
                _unconfirmedLayout = null;
                AddLog($"{current.Label} moved to {proposal.X}, {proposal.Y}.");
                return;
            }
            result = "The previous display layout is back.";
        } catch (Exception ex) {
            result = ex.Message;
            failed = true;
        }
        try {
            if (RestoreUnconfirmedLayout()?.RestartRequired == true) {
                result = "Restart Windows to get the previous display layout back.";
            }
        } catch (Exception ex) {
            result = $"Could not put the previous display layout back. {ex.Message}";
            failed = true;
        }
        DetectDisplays(this, args);
        AddLog(result, failed);
    }

    private static DisplayModeApplyResult MoveDisplays(IEnumerable<(string DeviceName, int Left, int Top)> positions) =>
        new MonitorService(DesktopManagerWrapper.Create()).SetMonitorPositions(positions.ToArray());

    /// <summary>Puts back the layout from before a change that nobody confirmed. A failure keeps it for another try.</summary>
    private DisplayModeApplyResult? RestoreUnconfirmedLayout() {
        if (_unconfirmedLayout is not { } before) {
            return null;
        }
        var restored = MoveDisplays(before.Select(d => (d.Item.Monitor.DeviceName, d.Bounds.Left, d.Bounds.Top)));
        _unconfirmedLayout = null;
        return restored;
    }

    /// <summary>Covers an exit during the countdown and a restore that failed. A layout changed since then is left alone.</summary>
    private void RestoreLayoutOnExit() {
        if (_unconfirmedLayout != null && DisplayTile.Read(_monitors).Any(d =>
            (d.Item.Monitor.DeviceName, d.Bounds.Left, d.Bounds.Top) == _unconfirmedMove)) {
            RestoreUnconfirmedLayout();
        }
    }

    /// <summary>Asks to keep a new layout. No answer means no, because the dialog may be on a display that is hard to reach.</summary>
    private async Task<bool> KeepLayout() {
        int seconds = 15;
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void ShowTime() => text.Text = $"The previous layout comes back in {seconds} seconds.";
        ShowTime();
        var dialog = new ContentDialog { XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "Keep this display layout?", Content = text,
            PrimaryButtonText = "Keep", CloseButtonText = "Go back", DefaultButton = ContentDialogButton.Close };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => {
            if (--seconds <= 0) {
                timer.Stop();
                dialog.Hide();
                return;
            }
            ShowTime();
        };
        timer.Start();
        try {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        } finally {
            timer.Stop();
        }
    }

    private const string SeparatedMessage = "Every display must touch another one. Move the display that depends on this one first.";

    private static DisplayTile ValidatePosition(IReadOnlyList<DisplayTile> displays, DisplayTile requested, int x, int y) {
        var current = CurrentDisplay(displays, requested);
        if (current.Item.Monitor.IsPrimary) {
            throw new InvalidOperationException("The selected display became primary.");
        }
        var target = new MonitorPosition(x, y, x + current.Width, y + current.Height);
        var others = displays.Where(d => d != current).Select(d => d.Bounds).ToArray();
        if (others.Any(other => DisplayDocking.Overlaps(other, target)) || !DisplayDocking.AllTouch(others.Append(target).ToArray())) {
            throw new InvalidOperationException(SeparatedMessage);
        }
        return current;
    }

    private static DisplayTile CurrentDisplay(IReadOnlyList<DisplayTile> displays, DisplayTile? requested) {
        if (requested != null) {
            var live = displays.SingleOrDefault(d =>
                d.Item.Monitor.DeviceName == requested.Item.Monitor.DeviceName &&
                d.Item.Monitor.DeviceId == requested.Item.Monitor.DeviceId && d.Item.Monitor.Index == requested.Item.Monitor.Index);
            if (live != null && live.Position == requested.Position && live.Resolution == requested.Resolution) {
                return live;
            }
        }
        throw new InvalidOperationException("Display layout changed. Detect displays and select the target again.");
    }

    private async void DisplaySettings(object sender, RoutedEventArgs args) {
        if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:display"))) {
            AddLog("Windows display settings are unavailable.", true);
        }
    }

    private void IdentifyDisplays(object sender, RoutedEventArgs args) => ShowDisplayNumbers();

    private bool ShowDisplayNumbers() {
        bool shown = _displays.Count > 0;
        foreach (var tile in _displays) {
            var b = tile.Bounds;
            if (!VisualCue.TryShow(b.Left + (tile.Width - 156) / 2, b.Top + (tile.Height - 110) / 2, 156, 110, tile.Number.ToString())) {
                shown = false;
                AddLog($"Could not identify display {tile.Number}.", true);
            }
        }
        return shown;
    }

    private void CreatePlacementButtons() {
        for (int i = 0; i < 3; i++) {
            PlacementGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PlacementGrid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        string[] arrows = ["↖", "↑", "↗", "←", "◎", "→", "↙", "↓", "↘"];
        for (int i = 0; i < GridPlacement.Positions.Length; i++) {
            var button = new Button { Tag = GridPlacement.Positions[i], Height = 50, HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(1), Content = new StackPanel { Children = {
                    new TextBlock { Text = arrows[i], FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = GridPlacement.Positions[i], FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
                } } };
            AutomationProperties.SetName(button, GridPlacement.Positions[i]);
            button.Click += PlaceActive;
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            PlacementGrid.Children.Add(button);
        }
    }

    private void PlaceActive(object sender, RoutedEventArgs args) =>
        Place((string)((Button)sender).Tag, _selectedDisplay);

    private WindowInfo PlacementWindow(DisplayTile? selection, DisplayTile tile, WindowInfo? expected, bool named) {
        var window = (named ? _desktop.GetWindow(expected!.Handle, false, false, false, false) : LiveTarget())
            ?? throw new InvalidOperationException("The selected window is unavailable. Preview the command again.");
        if (expected != null && (window.Handle != expected.Handle || window.ThreadId != expected.ThreadId ||
            window.ProcessId != expected.ProcessId || window.MonitorIndex != expected.MonitorIndex ||
            window.Left != expected.Left || window.Top != expected.Top || window.Right != expected.Right ||
            window.Bottom != expected.Bottom || window.State != expected.State || !DisplayRecoverySession.EligibleTarget(window) ||
            window.Title != expected.Title || tile.Number != selection?.Number ||
            tile.Item.Identity.StableKey != selection?.Item.Identity.StableKey)) {
            throw new InvalidOperationException("Command target changed. Preview the command again.");
        }
        return window;
    }

    private bool Place(string position, DisplayTile? selection, WindowInfo? expected = null, bool named = false,
        WindowPosition? identity = null) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try {
            var tile = CurrentDisplay(DisplayTile.Read(_monitors), selection);
            var window = PlacementWindow(selection, tile, expected, named);
            var area = UseWorkArea.IsOn ? tile.Item.Monitor.WorkingArea : tile.Bounds;
            var request = GridPlacement.Create(position, window, area, tile.Item.Monitor.Index);
            if (expected != null) {
                var pinned = new WorkflowWindow(expected, identity ?? new WindowManager().GetWindowPosition(window));
                request.VerifyTarget = pinned.VerifyPlacement;
            }
            var result = new WindowPlacementService().Apply(request);
            AddLog($"{position} • {tile.Label} • {(result.Verified ? "Verified" : "Unverified")} • {clock.Elapsed.TotalMilliseconds:F1} ms");
            return result.Verified && result.ResolvedHandle == window.Handle && result.Window.Handle == window.Handle;
        } catch (Exception ex) {
            AddLog($"Window placement failed. {ex.Message}", true);
            return false;
        }
    }

    private void InspectActive(object sender, RoutedEventArgs args) {
        var target = LiveTarget();
        Navigate("Automation", target);
    }
}
