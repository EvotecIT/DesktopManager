using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private IReadOnlyList<DisplayTile> _displays = Array.Empty<DisplayTile>();
    private DisplayTile? _selectedDisplay;
    private (DisplayTile Tile, int X, int Y)? _proposal;
    private static readonly string[] Positions = ["Top Left", "Top", "Top Right", "Left", "Center", "Right", "Bottom Left", "Bottom", "Bottom Right"];

    private void DetectDisplays(object sender, RoutedEventArgs args) {
        try {
            _displays = DisplayTile.Read(_monitors);
            SelectDisplay(_displays.FirstOrDefault(d => d.Item.Monitor.DeviceId == _selectedDisplay?.Item.Monitor.DeviceId)
                ?? _displays.FirstOrDefault(d => d.Item.Monitor.IsPrimary) ?? _displays.FirstOrDefault());
            if (_external == null) {
                WindowTarget.Text = "Activate another window first.";
            }
            DashboardStatus.Text = $"{_displays.Count} connected display(s)";
        } catch (Exception ex) {
            _displays = Array.Empty<DisplayTile>();
            SelectDisplay(null);
            AddLog($"Display detection failed. {ex.Message}", true);
        }
        RefreshRuleSummaries();
    }

    private void SelectDisplay(DisplayTile? tile) {
        if (_proposal != null) {
            DashboardStatus.Text = "Display preview cleared.";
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
        if (tile != null) {
            DisplayBadge.Background = DisplayMap.Accent(tile);
            var monitor = tile.Item.Monitor;
            string rate = tile.Hertz > 1 ? $"{tile.Hertz} Hz" : "Unknown";
            DisplayDetails.Text = $"Position       {tile.Position}\nScale           {tile.ScaleText}\nRefresh        {rate}\nDevice         {monitor.DeviceName}\nPrimary        {(monitor.IsPrimary ? "Yes" : "No")}";
        }
    }

    private void ProposePosition(DisplayTile tile, int x, int y) {
        // A second drag starts from the preview, but must validate against the detected display.
        tile = _displays.Single(d => d.Number == tile.Number);
        SelectDisplay(tile);
        if (tile.Item.Monitor.IsPrimary || string.IsNullOrEmpty(tile.Item.Monitor.DeviceId)) {
            AddLog("Choose a secondary display with a stable identity.");
            return;
        }
        // Snap the closest edge to its neighbour in physical desktop pixels.
        int snap = Math.Max(32, tile.Width / 15);
        foreach (var other in _displays.Where(d => d != tile)) {
            if (Math.Abs(x - other.Bounds.Right) < snap) {
                x = other.Bounds.Right;
            } else if (Math.Abs(x + tile.Width - other.Bounds.Left) < snap) {
                x = other.Bounds.Left - tile.Width;
            } else if (Math.Abs(x - other.Bounds.Left) < snap) {
                x = other.Bounds.Left;
            }
            if (Math.Abs(y - other.Bounds.Bottom) < snap) {
                y = other.Bounds.Bottom;
            } else if (Math.Abs(y + tile.Height - other.Bounds.Top) < snap) {
                y = other.Bounds.Top - tile.Height;
            } else if (Math.Abs(y - other.Bounds.Top) < snap) {
                y = other.Bounds.Top;
            }
        }
        if (OverlapsDisplay(_displays, tile, x, y)) {
            AddLog(OverlapMessage, true);
            return;
        }
        var preview = tile with { Bounds = new MonitorPosition(x, y, x + tile.Width, y + tile.Height) };
        DisplayCanvas.Show(_displays.Select(d => d == tile ? preview : d).ToArray(), preview);
        _proposal = (tile, x, y);
        CommitLayout.IsEnabled = true;
        DashboardStatus.Text = $"Preview • {tile.Label} at {x}, {y}. Apply or reset this change.";
    }

    private async void CommitPosition(object sender, RoutedEventArgs args) {
        if (_proposal is not { } proposal || !await Confirm("Apply display position?",
            $"Move {proposal.Tile.Label} to {proposal.X}, {proposal.Y} in Windows display settings?", "Apply")) {
            return;
        }
        try {
            var current = ValidatePosition(DisplayTile.Read(_monitors), proposal.Tile, proposal.X, proposal.Y);
            current.Item.Monitor.SetMonitorPosition(proposal.X, proposal.Y);
            DetectDisplays(this, args);
            AddLog("Display position submitted. Check the detected layout.");
        } catch (Exception ex) {
            AddLog(ex.Message, true);
        }
    }

    private const string OverlapMessage = "Displays cannot overlap. Drag the display next to another one.";

    private static bool OverlapsDisplay(IReadOnlyList<DisplayTile> displays, DisplayTile tile, int x, int y) =>
        displays.Any(d => d != tile && d.Bounds.Left < (long)x + tile.Width && d.Bounds.Right > x &&
            d.Bounds.Top < (long)y + tile.Height && d.Bounds.Bottom > y);

    private static DisplayTile ValidatePosition(IReadOnlyList<DisplayTile> displays, DisplayTile requested, int x, int y) {
        var current = CurrentDisplay(displays, requested);
        if (current.Item.Monitor.IsPrimary) {
            throw new InvalidOperationException("The selected display became primary.");
        }
        if (OverlapsDisplay(displays, current, x, y)) {
            throw new InvalidOperationException(OverlapMessage);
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

    private void IdentifyDisplays(object sender, RoutedEventArgs args) {
        foreach (var tile in _displays) {
            var b = tile.Bounds;
            if (!VisualCue.TryShow(b.Left + (tile.Width - 156) / 2, b.Top + (tile.Height - 110) / 2, 156, 110, tile.Number.ToString())) {
                AddLog($"Could not identify display {tile.Number}.", true);
            }
        }
    }

    private void CreatePlacementButtons() {
        for (int i = 0; i < 3; i++) {
            PlacementGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PlacementGrid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        string[] arrows = ["↖", "↑", "↗", "←", "◎", "→", "↙", "↓", "↘"];
        for (int i = 0; i < Positions.Length; i++) {
            var button = new Button { Tag = Positions[i], Height = 50, HorizontalAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(1), Content = new StackPanel { Children = {
                    new TextBlock { Text = arrows[i], FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = Positions[i], FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center }
                } } };
            AutomationProperties.SetName(button, Positions[i]);
            button.Click += PlaceActive;
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            PlacementGrid.Children.Add(button);
        }
    }

    private void PlaceActive(object sender, RoutedEventArgs args) =>
        Place((string)((Button)sender).Tag, _selectedDisplay);

    private void Place(string position, DisplayTile? selection, WindowInfo? expected = null) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try {
            var tile = CurrentDisplay(DisplayTile.Read(_monitors), selection);
            var window = LiveTarget() ?? throw new InvalidOperationException("Activate another application before moving it.");
            if (expected != null && (window.Handle != expected.Handle || window.ThreadId != expected.ThreadId ||
                window.ProcessId != expected.ProcessId || window.MonitorIndex != expected.MonitorIndex ||
                window.Left != expected.Left || window.Top != expected.Top || window.Right != expected.Right ||
                window.Bottom != expected.Bottom || window.State != expected.State || !DisplayRecoverySession.EligibleTarget(window) ||
                window.Title != expected.Title || tile.Number != selection?.Number ||
                tile.Item.Identity.StableKey != selection?.Item.Identity.StableKey)) {
                throw new InvalidOperationException("Command target changed. Preview the command again.");
            }
            var area = UseWorkArea.IsOn ? tile.Item.Monitor.WorkingArea : tile.Bounds;
            int width = area.Right - area.Left, height = area.Bottom - area.Top;
            int index = Array.IndexOf(Positions, position);
            int col = index % 3, row = index / 3;
            var request = new WindowPlacementRequest { TargetWindowHandle = window.Handle, MonitorIndex = tile.Item.Monitor.Index, MaxAttempts = 1 };
            if (position is "Maximize" or "Restore") {
                request.Placement = position == "Maximize" ? WindowPlacementKind.Maximize : WindowPlacementKind.Restore;
            } else if (index >= 0) {
                bool center = index == 4;
                int sourceWidth = window.Right - window.Left;
                int sourceHeight = window.Bottom - window.Top;
                if (center && (MonitorNativeMethods.IsIconic(window.Handle) || window.State == WindowState.Maximize)) {
                    var normal = WorkspaceWindowPlacement.GetNormalBounds(window.Handle);
                    sourceWidth = normal.Right - normal.Left;
                    sourceHeight = normal.Bottom - normal.Top;
                }
                int w = center ? Math.Clamp(sourceWidth, 1, width) : col == 1 ? width : width / 2;
                int h = center ? Math.Clamp(sourceHeight, 1, height) : row == 1 ? height : height / 2;
                request.Placement = WindowPlacementKind.ExactRectangle;
                request.ExactLeft = area.Left + (width - w) * col / 2;
                request.ExactTop = area.Top + (height - h) * row / 2;
                request.ExactWidth = w;
                request.ExactHeight = h;
            } else {
                return;
            }
            var result = new WindowPlacementService().Apply(request);
            AddLog($"{position} • {tile.Label} • {(result.Verified ? "Verified" : "Unverified")} • {clock.Elapsed.TotalMilliseconds:F1} ms");
        } catch (Exception ex) {
            AddLog($"Window placement failed. {ex.Message}", true);
        }
    }

    private void InspectActive(object sender, RoutedEventArgs args) {
        var target = LiveTarget();
        Navigate("Automation", target);
    }
}
