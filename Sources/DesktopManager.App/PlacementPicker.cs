using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DesktopManager.App;

/// <summary>Chooses a display and a position for a window. Hotkeys and window rules share it.</summary>
internal sealed partial class PlacementPicker : StackPanel {
    private static readonly (string Placement, string Glyph)[] Cells = [
        (WindowPlacements.TopLeft, "↖"), (WindowPlacements.TopHalf, "↑"), (WindowPlacements.TopRight, "↗"),
        (WindowPlacements.LeftHalf, "←"), (WindowPlacements.Center, "◎"), (WindowPlacements.RightHalf, "→"),
        (WindowPlacements.BottomLeft, "↙"), (WindowPlacements.BottomHalf, "↓"), (WindowPlacements.BottomRight, "↘")
    ];

    private readonly ComboBox _display = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Dictionary<string, ToggleButton> _buttons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ToggleButton _fixed;
    private readonly ToggleButton _restore;
    private string _placement = WindowPlacements.Maximize;
    private bool _loading;

    /// <summary>Raised when the person changes the display or position.</summary>
    internal event Action? Changed;

    public PlacementPicker() {
        Spacing = 8;
        AutomationProperties.SetName(_display, "Display");
        Children.Add(new TextBlock { Text = "Display", Style = (Style)Application.Current.Resources["FieldLabel"] });
        Children.Add(_display);
        Children.Add(new TextBlock { Text = "Position", Style = (Style)Application.Current.Resources["FieldLabel"], Margin = new Thickness(0, 6, 0, 0) });
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (int index = 0; index < 3; index++) {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        for (int index = 0; index < Cells.Length; index++) {
            var button = AddButton(Cells[index].Placement, Cells[index].Glyph);
            Grid.SetRow(button, index / 3);
            Grid.SetColumn(button, index % 3);
            grid.Children.Add(button);
        }
        Children.Add(grid);
        var whole = new Grid { ColumnSpacing = 6 };
        whole.ColumnDefinitions.Add(new ColumnDefinition());
        whole.ColumnDefinitions.Add(new ColumnDefinition());
        whole.Children.Add(AddButton(WindowPlacements.Maximize, null));
        _restore = AddButton(WindowPlacements.Restore, null);
        Grid.SetColumn(_restore, 1);
        whole.Children.Add(_restore);
        Children.Add(whole);
        _fixed = AddButton(WindowPlacements.ExactRectangle, null);
        Children.Add(_fixed);
        _display.SelectionChanged += (_, _) => {
            if (!_loading) {
                Changed?.Invoke();
            }
        };
    }

    private ToggleButton AddButton(string placement, string? glyph) {
        string label = placement == WindowPlacements.ExactRectangle ? "Fixed position" : ActionText.Placement(placement);
        var content = new StackPanel();
        if (glyph != null) {
            content.Children.Add(new TextBlock { Text = glyph, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center });
        }
        content.Children.Add(new TextBlock { Text = label.Replace(" quarter", ""), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        var button = new ToggleButton { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 5, 2, 6) };
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
        button.Click += (_, _) => {
            Select(placement);
            Changed?.Invoke();
        };
        _buttons.Add(placement, button);
        return button;
    }

    private void Select(string placement) {
        _placement = placement;
        foreach (var pair in _buttons) {
            pair.Value.IsChecked = string.Equals(pair.Key, placement, StringComparison.OrdinalIgnoreCase);
        }
        // A restored or fixed window has no display to choose.
        _display.IsEnabled = !Matches(WindowPlacements.Restore) && !Matches(WindowPlacements.ExactRectangle);
    }

    private bool Matches(string placement) => string.Equals(_placement, placement, StringComparison.OrdinalIgnoreCase);

    /// <summary>Shows a saved action.</summary>
    /// <param name="action">Action to show.</param>
    /// <param name="displays">Connected displays.</param>
    /// <param name="hotkey">Whether to offer choices that depend on where the window is now.</param>
    internal void Load(WindowHotkeyActionDefinition action, IReadOnlyList<DisplayTile> displays, bool hotkey) {
        _loading = true;
        try {
            var options = MonitorOption.Create(displays, hotkey);
            var selected = MonitorOption.Find(options, action);
            _display.ItemsSource = options;
            _display.SelectedItem = selected;
            bool restore = string.Equals(action.Placement, WindowPlacements.Restore, StringComparison.OrdinalIgnoreCase);
            _restore.Visibility = hotkey || restore ? Visibility.Visible : Visibility.Collapsed;
            _fixed.Visibility = string.Equals(action.Placement, WindowPlacements.ExactRectangle, StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
            Select(action.Placement ?? "");
        } finally {
            _loading = false;
        }
    }

    /// <summary>Writes the chosen display and position to an action.</summary>
    /// <param name="action">Action to change.</param>
    internal void Write(WindowHotkeyActionDefinition action) {
        action.Placement = _placement;
        if (_display.SelectedItem is MonitorOption option) {
            action.Monitor = option.Target;
            action.MonitorIndex = option.Index;
            action.MonitorStableKey = option.StableKey;
        }
    }
}
