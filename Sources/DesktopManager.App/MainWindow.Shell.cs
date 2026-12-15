using DesktopManager.App.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.Graphics;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private readonly Dictionary<string, Button> _navigation = new();
    private readonly Dictionary<string, FrameworkElement> _pages = new();
    private readonly DesktopAutomationService _desktop = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _targetTimer;
    private WindowInfo? _external;
    private bool _compactRail;
    private string _current = "Monitors";

    private void InitializeShell() {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        AppWindow.TitleBar.ButtonForegroundColor = Colors.Black;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(_windowHandle) / 96d;
        int w = Math.Min((int)(1400 * scale), area.Width - 24);
        int h = Math.Min((int)(932 * scale), area.Height - 24);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        AppVersion.Text = "v" + typeof(App).Assembly.GetName().Version?.ToString(3);

        void Page(string name, string glyph, FrameworkElement view, bool utility = false) {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 17 });
            content.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var link = new Button { Content = content, Tag = name, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, Height = 42, Foreground = DisplayMap.Brush(0xFFFFFF),
                BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 0, 2, 0) };
            AutomationProperties.SetName(link, name);
            ToolTipService.SetToolTip(link, name);
            link.Click += OpenPage;
            (utility ? Utilities : Navigation).Children.Add(link);
            _navigation.Add(name, link);
            _pages.Add(name, view);
        }
        Page("Monitors", "\uE7F4", MonitorsPage);
        Page("Hotkeys", "\uE765", HotkeysPage);
        Page("Layout Rules", "\uECA5", MonitorsPage);
        Page("Automation", "\uE945", AutomationPage);
        Page("Desktop state", "\uE770", StatePage);
        Page("Workspace", "\uE8B7", WorkspacePanel);
        Page("Diagnostics", "\uE9D9", DiagnosticsPage);
        Page("Startup", "\uE7E8", SettingsPage);
        Page("Display color", "\uE790", ColorPage, true);
        Page("Settings", "\uE713", SettingsPage, true);
        Navigate("Monitors");
        AutomationPage.Initialize(_windowHandle, AddLog);
        DisplayCanvas.Selected += SelectDisplay;
        DisplayCanvas.Proposed += ProposePosition;
        CreatePlacementButtons();
        DetectDisplays(this, new RoutedEventArgs());
        RefreshStatus();
        CaptureTarget();
        _targetTimer.Interval = TimeSpan.FromMilliseconds(350);
        _targetTimer.Tick += (_, _) => CaptureTarget();
        _targetTimer.Start();
        Activated += (_, e) => {
            if (e.WindowActivationState == WindowActivationState.Deactivated) {
                CaptureTarget();
            }
        };
        AppWindow.Closing += (_, e) => {
            if (!e.Cancel && (StopBenchmarkBeforeExit() || DeferTaskbarExit())) {
                e.Cancel = true;
                _exitRequested = false;
                return;
            }
            if (!e.Cancel && !AutomationPage.CanClose()) {
                e.Cancel = true;
                _exitRequested = false;
                ShowAutomationForExit();
            }
        };
    }

    private void DisposeShell() {
        _exitRequested = true;
        _targetTimer.Stop();
        _benchmarkRun?.Cancel();
        _listening?.Cancel();
        _assistant?.Dispose();
        AutomationPage.Stop();
        _flyout?.Close();
    }

    private void CaptureTarget() {
        try {
            var handle = MonitorNativeMethods.GetForegroundWindow();
            if (handle == IntPtr.Zero || handle == _windowHandle || handle == _external?.Handle ||
                MonitorNativeMethods.GetWindowThreadProcessId(handle, out uint pid) == 0 || pid == Environment.ProcessId) {
                return;
            }
            var window = _desktop.GetWindow(handle, false, false, includeEmptyTitles: false);
            if (window == null || window.ProcessId != pid || string.IsNullOrEmpty(window.Title)) {
                return;
            }
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            if (process.ProcessName is "ShellExperienceHost" or "StartMenuExperienceHost" or "SearchHost") {
                return;
            }
            _external = window;
            WindowTarget.Text = $"Last active • {process.ProcessName}  0x{handle.ToInt64():X}";
        } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) {
            // Foreground windows can close during a sample.
        }
    }

    private WindowInfo? LiveTarget() {
        if (_external != null && MonitorNativeMethods.GetWindowThreadProcessId(_external.Handle, out uint pid) != 0 &&
            pid == _external.ProcessId && _desktop.GetWindow(_external.Handle, false, false) is { } current &&
            current.ProcessId == _external.ProcessId && current.ThreadId == _external.ThreadId) {
            _external = current;
            return current;
        }
        _external = null;
        WindowTarget.Text = "Activate another window first.";
        return null;
    }

    private void RefreshStatus() {
        HotkeyStatus.Text = !_profile.Enabled ? "Hotkeys paused" : _runtime.RegisteredCount > 0
            ? $"Hotkeys active • {_runtime.RegisteredCount}" : "No hotkeys registered";
        ProfileStatus.Text = $"Hotkey profile   {_profile.ProfileName}";
    }

    private void ToggleSidebar(object sender, RoutedEventArgs args) => SetRail(!_compactRail);

    private void SetRail(bool compact) {
        _compactRail = compact;
        Sidebar.Width = compact ? 58 : 190;
        foreach (var link in _navigation.Values) {
            ((StackPanel)link.Content).Children[1].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ShellResized(object sender, SizeChangedEventArgs args) {
        if (_navigation.Count == 0) {
            return;
        }
        if ((args.PreviousSize.Width < 1120) != (args.NewSize.Width < 1120) || args.PreviousSize.Width == 0) {
            SetRail(args.NewSize.Width < 1120);
        }
        SideDetails.Width = args.NewSize.Width < 1100 ? 260 : 294;
        ProfileTab.Visibility = args.NewSize.Width < 760 || _current != "Monitors" ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ViewportResized(object sender, SizeChangedEventArgs args) {
        Viewport.Width = Math.Max(900, args.NewSize.Width);
        Viewport.Height = Math.Max(590, args.NewSize.Height);
    }

    private void DashboardResized(object sender, SizeChangedEventArgs args) {
        Dashboard.Height = Math.Max(620, args.NewSize.Height);
        SizeRuleTable();
    }

    private void SizeRuleTable() {
        var ruleRow = Dashboard.RowDefinitions[3];
        double available = double.IsNaN(Dashboard.Height) ? 620 : Dashboard.Height;
        double limit = _current == "Layout Rules" ? available - 100 : Math.Max(160, available - 390);
        ruleRow.Height = new GridLength(Math.Min(limit, 88 + 50 * Math.Max(_ruleOptions.Count, 1)));
    }

    private void OpenPage(object sender, RoutedEventArgs args) => Navigate((string)((FrameworkElement)sender).Tag);

    private void Navigate(string name, WindowInfo? target = null) {
        ShowPage(name);
        if (name == "Automation") {
            AutomationPage.ActivateInspector(target);
        }
    }

    private void ShowPage(string name) {
        if (name != "Automation") {
            AutomationPage.Disarm();
        }
        _current = name;
        var view = _pages[name];
        foreach (var pair in _pages) {
            pair.Value.Visibility = pair.Value == view ? Visibility.Visible : Visibility.Collapsed;
            bool selected = pair.Key == name;
            _navigation[pair.Key].Background = DisplayMap.Brush(0xFFFFFF, selected ? (byte)25 : (byte)0);
            _navigation[pair.Key].BorderBrush = DisplayMap.Brush(0x409CEF, selected ? (byte)255 : (byte)0);
        }
        PageTitle.Text = name == "Monitors" ? "Monitor Layout" : name;
        ProfileTab.Visibility = name == "Monitors" && (Shell.ActualWidth == 0 || Shell.ActualWidth >= 760)
            ? Visibility.Visible : Visibility.Collapsed;
        Dashboard.RowDefinitions[0].Height = name == "Layout Rules" ? new GridLength(0) : GridLength.Auto;
        Dashboard.RowDefinitions[1].MinHeight = name == "Layout Rules" ? 0 : 260;
        Dashboard.RowDefinitions[1].Height = new GridLength(name == "Layout Rules" ? 0 : 3, GridUnitType.Star);
        Dashboard.Children[0].Visibility = Dashboard.Children[1].Visibility = name == "Layout Rules" ? Visibility.Collapsed : Visibility.Visible;
        SideDetails.Visibility = name == "Layout Rules" ? Visibility.Collapsed : Visibility.Visible;
        SizeRuleTable();
    }

    private void StartRule(object sender, RoutedEventArgs args) {
        Navigate("Hotkeys");
        RuleTitlePatternBox.Focus(FocusState.Programmatic);
        RuleTitlePatternBox.StartBringIntoView();
    }

    private void ToggleDashboardRule(object sender, RoutedEventArgs args) {
        if ((sender as FrameworkElement)?.DataContext is WindowRuleOption item) {
            RulesList.SelectedItem = item;
            ToggleRuleButton_Click(sender, args);
        }
    }

    private async void EditRule(object sender, RoutedEventArgs args) {
        if (TryBlockRecoveryProfileEdit() || !TryGetSelectedRule(out var rule, out var layout) || rule?.Match == null || layout == null) {
            AddLog("Select a rule to edit.");
            return;
        }
        var name = new TextBox { Header = "Rule name", Text = rule.Name };
        var title = new TextBox { Header = "Window title pattern", Text = rule.Match.TitlePattern };
        var process = new TextBox { Header = "Process name pattern", Text = rule.Match.ProcessNamePattern };
        var fields = new StackPanel { Spacing = 10, Children = { name, title, process } };
        if (await Confirm($"Edit rule in {layout.Name}", fields, "Save") && !string.IsNullOrWhiteSpace(name.Text) &&
            TryGetSelectedRule(out var current, out _) && current == rule) {
            var previous = (rule.Name, rule.Match.TitlePattern, rule.Match.ProcessNamePattern);
            rule.Name = name.Text.Trim();
            rule.Match.TitlePattern = title.Text;
            rule.Match.ProcessNamePattern = process.Text;
            if (!TrySaveRuleChange(() => (rule.Name, rule.Match.TitlePattern, rule.Match.ProcessNamePattern) = previous)) {
                return;
            }
            RefreshRuleOptions(layout.Id, rule.Id);
            AddLog($"Updated {rule.Name}.");
        }
    }

    private bool TrySaveRuleChange(Action undo) {
        try {
            SaveProfile();
        } catch (Exception ex) {
            undo();
            AddLog($"Could not save the rule. {ex.Message}", true);
            ValidationInfo.Title = "Rule change was not saved";
            ValidationInfo.Message = ex.Message;
            ValidationInfo.IsOpen = true;
            return false;
        }
        RefreshProfileWarnings();
        return true;
    }

    private async void ConfirmDelete(object sender, RoutedEventArgs args) {
        if (TryGetSelectedRule(out var rule, out var layout) && rule != null && layout != null &&
            await Confirm($"Delete rule from {layout.Name}?", rule.Name, "Delete") && TryGetSelectedRule(out var current, out _) && current == rule) {
            DeleteRuleButton_Click(sender, args);
        }
    }

    private async Task<bool> Confirm(string title, object content, string label) {
        var dialog = new ContentDialog { XamlRoot = Shell.XamlRoot, Title = title, Content = content,
            PrimaryButtonText = label, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void Exit_Click(object sender, RoutedEventArgs args) => ExitFromTray();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
