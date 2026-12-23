using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private Window? _flyout;
    private RectInt32 _flyoutArea;
    private bool _anchorTop;
    private string? _selectedQuickDisplay;

    private void OpenQuickPanel(object sender, RoutedEventArgs args) => ShowQuickPanel();

    private void ShowQuickPanel() {
        try {
            if (_flyout == null) {
                _flyout = new Window { Title = "DesktopManager quick actions" };
                var presenter = OverlappedPresenter.Create();
                presenter.SetBorderAndTitleBar(false, false);
                presenter.IsAlwaysOnTop = true;
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                _flyout.AppWindow.SetPresenter(presenter);
                // Tool windows stay out of Alt+Tab even on desktops without Explorer.
                var handle = WinRT.Interop.WindowNative.GetWindowHandle(_flyout);
                var style = MonitorNativeMethods.GetWindowLongPtr(handle, -20).ToInt64();
                MonitorNativeMethods.SetWindowLongPtr(handle, -20, new IntPtr((style & ~0x40000L) | 0x80));
                _flyout.Activated += (sender, e) => {
                    if (e.WindowActivationState == WindowActivationState.Deactivated && !_exitRequested) {
                        // During activation transitions Windows can momentarily have no foreground window.
                        DispatcherQueue.TryEnqueue(() => {
                            var foreground = MonitorNativeMethods.GetForegroundWindow();
                            if (ReferenceEquals(sender, _flyout) && foreground != IntPtr.Zero && foreground != handle) {
                                _flyout?.AppWindow.Hide();
                            }
                        });
                    }
                };
                _flyout.Closed += (_, _) => _flyout = null;
            }
            CaptureTarget();
            GetCursorPos(out var point);
            var area = DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary);
            var work = area.WorkArea;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_flyout);
            _flyout.AppWindow.Move(new PointInt32(work.X, work.Y));
            double scale = GetDpiForWindow(hwnd) / 96d;
            int width = Math.Min((int)(450 * scale), work.Width - 16);
            int height = Math.Min((int)(803 * scale), work.Height - 16);
            int x = Math.Clamp(point.X - width / 2, work.X + 8, work.X + work.Width - width - 8);
            _flyoutArea = work;
            _anchorTop = point.Y < work.Y + work.Height / 2;
            int y = _anchorTop ? work.Y + 8 : work.Y + work.Height - height - 8;
            _flyout.AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            _selectedQuickDisplay = null;
            PopulateQuickPanel();
            _flyout.Activate();
            SetForegroundWindow(hwnd);
        } catch (Exception ex) {
            AddLog($"Quick actions unavailable. {ex.Message}", true);
            _flyout?.AppWindow.Hide();
            ShowFromTray();
        }
    }

    private void PopulateQuickPanel() {
        if (_flyout == null) {
            return;
        }
        bool dark = Shell.ActualTheme == ElementTheme.Dark;
        // Each symbol keeps its meaning in both themes; light needs a deeper shade to stay readable.
        SolidColorBrush Ink(uint onDark, uint onLight) => DisplayMap.Brush(dark ? onDark : onLight);
        var link = Ink(0x71BFFF, 0x105EA6);
        var quiet = Ink(0xBCC5D0, 0x536279);
        var line = Ink(0x3D434B, 0xDEE2E8);
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Spacing = 10, Padding = new Thickness(16, 14, 16, 10) };
        // Keep the window's XAML root and its automation provider alive between commands.
        var outer = _flyout.Content as Border;
        if (outer == null) {
            outer = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Child = new ScrollViewer() };
            outer.KeyDown += (_, e) => {
                if (e.Key == Windows.System.VirtualKey.Escape) {
                    _flyout?.AppWindow.Hide();
                    e.Handled = true;
                }
            };
            _flyout.Content = outer;
        }
        outer.RequestedTheme = Shell.ActualTheme;
        outer.Background = Ink(0x1C1F23, 0xF8F9FC);
        outer.BorderBrush = Ink(0x41464C, 0xCBD2DB);
        var scroller = (ScrollViewer)outer.Child;
        scroller.Content = body;
        void Open(string page) {
            _flyout?.AppWindow.Hide();
            ShowMainWindow();
            Navigate(page);
        }
        var header = new Grid();
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        heading.Children.Add(new FontIcon { Glyph = "\uE7F4", FontSize = 21, Foreground = link });
        heading.Children.Add(new TextBlock { Text = "DesktopManager", FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        header.Children.Add(heading);
        var settings = QuickButton("", "\uE713", () => Open("Settings"), Ink(0xE2E5EC, 0x25374D));
        settings.HorizontalAlignment = HorizontalAlignment.Right;
        settings.Height = 32;
        settings.Background = DisplayMap.Brush(0, 0);
        AutomationProperties.SetName(settings, "Settings");
        var automation = QuickButton("Automation", "\uE945", () => {
            _flyout?.AppWindow.Hide();
            ShowMainWindow();
            InspectActive(this, new RoutedEventArgs());
        });
        automation.Height = 32;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 6, Children = { automation, settings } };
        header.Children.Add(tools);
        body.Children.Add(header);
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        status.Children.Add(new FontIcon { Glyph = "\uE765", FontSize = 16, Foreground = link });
        status.Children.Add(new TextBlock { Text = HotkeyStatus.Text, FontSize = 13 });
        body.Children.Add(status);

        var tiles = DisplayTile.Read(_monitors);
        // A window can move between displays without changing the foreground handle.
        var activeMonitor = _selectedQuickDisplay == null ? LiveTarget()?.MonitorIndex : null;
        var target = _selectedQuickDisplay != null
            ? tiles.FirstOrDefault(d => string.Equals(d.Item.Identity.StableKey, _selectedQuickDisplay, StringComparison.OrdinalIgnoreCase))
            : tiles.FirstOrDefault(d => d.Item.Monitor.Index == activeMonitor)
                ?? tiles.FirstOrDefault(d => d.Item.Monitor.IsPrimary) ?? tiles.FirstOrDefault();
        var map = new DisplayMap { Height = 204, Background = Ink(0x191C20, 0xFFFFFF),
            BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
        map.Show(tiles, target, true);
        body.Children.Add(map);
        var label = new TextBlock { Text = target == null ? "Select a display" : $"Move the last window to display {target.Number}", FontSize = 13 };
        body.Children.Add(label);
        map.Selected += tile => {
            target = tile;
            _selectedQuickDisplay = tile.Item.Identity.StableKey;
            label.Text = $"Move the last window to display {tile.Number}";
            map.Show(tiles, tile, true);
        };

        var history = new StackPanel { BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
        void RefreshHistory() {
            history.Children.Clear();
            foreach (var item in _logEntries.Take(4)) {
                var row = new Grid { Padding = new Thickness(10, 7, 10, 7), ColumnSpacing = 9 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new FontIcon { Glyph = item.IsWarning ? "\uE7BA" : "\uE823", FontSize = 15,
                    Foreground = item.IsWarning ? Ink(0xFFBD59, 0x9A5B00) : link });
                var detail = new TextBlock { Text = item.Message, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                    MaxLines = item.IsWarning ? 2 : 1, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTipService.SetToolTip(detail, item.Message);
                var time = new TextBlock { Text = item.TimeText, FontSize = 12, Foreground = quiet };
                Grid.SetColumn(detail, 1);
                Grid.SetColumn(time, 2);
                row.Children.Add(detail);
                row.Children.Add(time);
                history.Children.Add(row);
            }
            if (_logEntries.Count == 0) {
                history.Children.Add(new TextBlock { Text = "No recent activity", Margin = new Thickness(12) });
            }
        }

        void Move(string position) {
            Place(position, target);
            RefreshHistory();
        }
        var move = new Grid { RowSpacing = 6, ColumnSpacing = 6 };
        for (int i = 0; i < 3; i++) {
            move.ColumnDefinitions.Add(new ColumnDefinition());
        }
        move.RowDefinitions.Add(new RowDefinition());
        move.RowDefinitions.Add(new RowDefinition());
        string[] names = ["Top Left", "Top Right", "Bottom Left", "Bottom Right", "Center", "Maximize"];
        string[] glyphs = ["↖", "↗", "↙", "↘", "◎", "\uE740"];
        for (int i = 0; i < names.Length; i++) {
            string name = names[i];
            var button = QuickButton(name, glyphs[i], () => Move(name), Ink(0xDEE7F1, 0x25374D));
            button.Height = 42;
            Grid.SetRow(button, i / 3);
            Grid.SetColumn(button, i % 3);
            move.Children.Add(button);
        }
        body.Children.Add(move);
        var actions = new Grid { ColumnSpacing = 8, RowSpacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        actions.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(Button button, int row, int column) {
            if (row >= actions.RowDefinitions.Count) {
                actions.RowDefinitions.Add(new RowDefinition());
            }
            Grid.SetRow(button, row);
            Grid.SetColumn(button, column);
            actions.Children.Add(button);
        }
        Add(QuickButton("Apply window rules", "\uE768", () => { ApplyLayoutRules(true); RefreshHistory(); }), 0, 0);
        Add(QuickButton(_profile.Enabled ? "Pause hotkeys" : "Resume hotkeys", _profile.Enabled ? "\uE769" : "\uE768",
            () => {
                if (ToggleHotkeysFromTray()) {
                    PopulateQuickPanel();
                } else {
                    RefreshHistory();
                }
            }, Ink(0xFFC64F, 0x9A5B00)), 0, 1);
        Add(QuickButton("Open DesktopManager", "\uE7F4", () => Open("Monitors")), 1, 0);
        Add(QuickButton("Diagnostics", "\uE9D9", () => Open("Diagnostics")), 1, 1);
        Add(QuickButton("Remember layout", "\uE74E", async () => {
            Open("Workspace");
            await WorkspacePanel.RunDisplayAction(DisplayAction.Remember);
        }), 2, 0);
        Add(QuickButton("Restore displays", "\uE777", async () => {
            Open("Workspace");
            await WorkspacePanel.RunDisplayAction(DisplayAction.Restore);
        }), 2, 1);
        Add(QuickButton("Check taskbar", "\uE7F4", () => {
            Open("Monitors");
            CheckTaskbar(this, new RoutedEventArgs());
        }), 3, 0);
        Add(QuickButton("Commands", "\uE756", () => {
            Open("Monitors");
            OpenCommands(this, new RoutedEventArgs());
        }), 3, 1);
        var rules = QuickButton(RuleSummary.Text,
            "\uE73E", () => Open("Window Rules"), Ink(0x91D468, 0x2E7D32));
        var row = new Grid();
        var caption = (StackPanel)rules.Content;
        rules.Content = null;
        row.Children.Add(caption);
        row.Children.Add(new FontIcon { Glyph = "\uE76C", FontSize = 12, Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Right });
        rules.Content = row;
        rules.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var back = QuickButton(WorkspacePanel.ActionName, "\uE80F", async () => {
            Open("Workspace");
            await WorkspacePanel.RunDisplayAction(DisplayAction.BackToWork);
        });
        ToolTipService.SetToolTip(back, WorkspacePanel.ProfileHint);
        Add(back, 4, 0);
        Grid.SetColumnSpan(back, 2);
        Add(rules, 5, 0);
        Grid.SetColumnSpan(rules, 2);
        body.Children.Add(actions);
        var recent = new Grid { Children = { new TextBlock { Text = "Recent", VerticalAlignment = VerticalAlignment.Center, FontSize = 13 } } };
        var clear = new Button { Content = "Clear", Foreground = link, Background = DisplayMap.Brush(0, 0),
            BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right };
        clear.Click += (_, _) => { _logEntries.Clear(); RefreshHistory(); };
        recent.Children.Add(clear);
        body.Children.Add(recent);
        RefreshHistory();
        body.Children.Add(history);
        var exit = new Button { Content = "Exit DesktopManager", HorizontalAlignment = HorizontalAlignment.Stretch, Foreground = link,
            Background = DisplayMap.Brush(0, 0), BorderThickness = new Thickness(0) };
        exit.Click += (_, _) => ExitFromTray();
        body.Children.Add(exit);
        body.SizeChanged += (_, e) => {
            if (_flyout?.Content != outer || !ReferenceEquals(scroller.Content, body) || outer.XamlRoot == null) {
                return;
            }
            var app = _flyout.AppWindow;
            var work = _flyoutArea;
            var scale = outer.XamlRoot.RasterizationScale;
            int frame = app.Size.Height - app.ClientSize.Height;
            int height = Math.Min((int)Math.Ceiling((body.DesiredSize.Height + 2) * scale) + frame, work.Height - 16);
            if (height > 0 && height != app.Size.Height) {
                int top = _anchorTop ? work.Y + 8 : work.Y + work.Height - height - 8;
                app.MoveAndResize(new RectInt32(app.Position.X, top, app.Size.Width, height));
            }
        };
    }

    private Button QuickButton(string label, string glyph, Action action, SolidColorBrush? color = null) {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new FontIcon { Glyph = glyph, FontFamily = new FontFamily(glyph[0] < 0xE000 ? "Segoe UI Symbol" : "Segoe Fluent Icons"),
            FontSize = 17, Foreground = color ?? DisplayMap.Brush(Shell.ActualTheme == ElementTheme.Dark ? 0x62B6FFu : 0x105EA6u) });
        if (label.Length > 0) {
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        }
        var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 46,
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(9, 0, 4, 0), CornerRadius = new CornerRadius(6) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }
}
