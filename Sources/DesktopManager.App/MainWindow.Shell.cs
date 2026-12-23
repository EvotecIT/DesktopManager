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
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        Shell.ActualThemeChanged += (_, _) => ShowThemeInTitleBar();
        ShowThemeInTitleBar();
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
        Page("Hotkeys", "\uE765", HotkeysView);
        Page("Window Rules", "\uECA5", RulesView);
        Page("Workspace", "\uE8B7", WorkspacePanel);
        Page("Automation", "\uE945", AutomationPage);
        Page("PC Controls", "\uE770", StatePage);
        Page("Diagnostics", "\uE9D9", DiagnosticsPage);
        Page("Settings", "\uE713", SettingsPage, true);
        _pages.Add("Color and HDR", ColorPage);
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
                HotkeysView.CancelRecording();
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
                return;
            }
            if (!e.Cancel && AskAboutEditsBeforeExit()) {
                e.Cancel = true;
                _exitRequested = false;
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
            WindowTarget.Text = $"{process.ProcessName} · {window.Title}";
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
    }

    private void ViewportResized(object sender, SizeChangedEventArgs args) {
        Viewport.Width = Math.Max(900, args.NewSize.Width);
        Viewport.Height = Math.Max(590, args.NewSize.Height);
    }

    private void DashboardResized(object sender, SizeChangedEventArgs args) {
        Dashboard.Height = Math.Max(480, args.NewSize.Height);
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
        }
        // Color and HDR is a tab of Monitors, so it has no link of its own.
        string link = view == ColorPage ? "Monitors" : name;
        foreach (var pair in _navigation) {
            bool selected = pair.Key == link;
            pair.Value.Background = DisplayMap.Brush(0xFFFFFF, selected ? (byte)25 : (byte)0);
            pair.Value.BorderBrush = DisplayMap.Brush(0x409CEF, selected ? (byte)255 : (byte)0);
        }
        bool display = view == MonitorsPage || view == ColorPage;
        PageTitle.Text = name;
        PageTitle.Visibility = display ? Visibility.Collapsed : Visibility.Visible;
        DisplayTabs.Visibility = display ? Visibility.Visible : Visibility.Collapsed;
        LayoutTab.IsChecked = view == MonitorsPage;
        ColorTab.IsChecked = view == ColorPage;
    }

    internal async Task<bool> Confirm(string title, object content, string? label) {
        var dialog = new ContentDialog { XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = title, Content = content,
            CloseButtonText = label == null ? "Close" : "Cancel", DefaultButton = ContentDialogButton.Close };
        if (label != null) {
            dialog.PrimaryButtonText = label;
        }
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>Asks what to do with unsaved edits. Returns null when the person wants to keep editing.</summary>
    internal async Task<bool?> AskToSave(string name) {
        var dialog = new ContentDialog { XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "Save your changes?",
            Content = new TextBlock { Text = $"“{name}” has changes that are not saved.", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "Save", SecondaryButtonText = "Discard", CloseButtonText = "Keep editing", DefaultButton = ContentDialogButton.Primary };
        return await dialog.ShowAsync() switch {
            ContentDialogResult.Primary => true,
            ContentDialogResult.Secondary => false,
            _ => null
        };
    }

    private void ApplyTheme() {
        Shell.RequestedTheme = _profile.Theme switch {
            AppThemes.Light => ElementTheme.Light,
            AppThemes.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }

    private void ShowThemeInTitleBar() {
        AppWindow.TitleBar.ButtonForegroundColor = Shell.ActualTheme == ElementTheme.Dark ? Colors.White : Colors.Black;
    }

    private void Exit_Click(object sender, RoutedEventArgs args) => ExitFromTray();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
