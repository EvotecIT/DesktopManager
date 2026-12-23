using DesktopManager.Cli;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using AppWindow = DesktopManager.Cli.AppWindow;

namespace DesktopManager.App;

/// <summary>Inspects exact controls and records verified actions without launching a second application.</summary>
public sealed partial class AutomationPanel : UserControl {
    private bool _demo;
    private bool _preview => !AllowActions.IsOn;
    private IntPtr Self { get; set; }
    private Action<string>? _log;
    private bool _loaded;
    private int Pane => Pages.Items.IndexOf(Pages.SelectedItem);
    private readonly DesktopAutomationService _service = new();
    private AppWindow? _owner;
    private CancellationTokenSource? _active;
    private bool _changing;
    private Action? _pendingInspection;
    private IntPtr Handle => DesktopHandleParser.Parse(_owner?.WindowHandle ?? throw new CommandLineException("Select a window."));
    private AppElement Selected => Elements.SelectedItem as AppElement ?? throw new CommandLineException("Select an element.");


    public AutomationPanel() {
        InitializeComponent();
    }

    internal void Initialize(IntPtr handle, Action<string> log) {
        Self = handle;
        _log = log;
    }

    internal void ActivateInspector(WindowInfo? initial = null) {
        if (initial == null && _loaded) {
            return;
        }
        if (_active != null) {
            if (initial != null) {
                _pendingInspection = () => ActivateInspector(initial);
                AllowActions.IsOn = false;
                Stop();
            } else if (_active.IsCancellationRequested) {
                // A quick return can beat the cancelled inventory's continuation.
                _pendingInspection ??= () => ActivateInspector();
            }
            return;
        }
        SetMode(false, initial?.Handle ?? IntPtr.Zero, initial?.ProcessId);
    }

    internal void Disarm() {
        _pendingInspection = null;
        AllowActions.IsOn = false;
        Stop();
    }

    internal void Stop() => _active?.Cancel();

    internal bool CanClose() {
        _pendingInspection = null;
        if (_active != null) {
            Stop();
            Report("Stopping. Wait for the operation to finish before closing.");
            return false;
        }
        if (_unsaved) {
            Pages.SelectedItem = Pages.Items[2];
            Report("Save or clear the recording before exiting.");
            return false;
        }
        return true;
    }

    private void InspectMode_Click(object sender, RoutedEventArgs args) => SetMode(false, IntPtr.Zero);
    private void DemoMode_Click(object sender, RoutedEventArgs args) => SetMode(true, Self);

    private void SetMode(bool demo, IntPtr handle, uint? expectedProcess = null) {
        if (_active != null) {
            return;
        }
        _demo = demo;
        ClearTarget();
        Pickers.Visibility = demo ? Visibility.Collapsed : Visibility.Visible;
        Sample.Visibility = demo ? Visibility.Visible : Visibility.Collapsed;
        WindowList.IsEnabled = !demo;
        WindowList.Visibility = demo ? Visibility.Collapsed : Visibility.Visible;
        DemoWindow.Visibility = demo ? Visibility.Visible : Visibility.Collapsed;
        Pages.SelectedItem = Pages.Items[0];
        Work(async () => {
            if (demo) {
                UpdateLayout();
                LoadSample();
            } else {
                await LoadWindows(handle, expectedProcess: expectedProcess);
            }
        });
    }

    private void ChangeMode(object sender, RoutedEventArgs args) {
        if (RunHint != null && RunSteps != null) {
            ApplyButton.IsEnabled = RunSteps.IsEnabled = AllowActions.IsOn;
            UpdateActionBar();
        }
    }

    private void UpdateActionBar() {
        ActionBar.Visibility = Pane == 0 ? Visibility.Visible : Visibility.Collapsed;
        RunHint.Visibility = Pane == 0 && !AllowActions.IsOn ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = Pane == 0 || _active != null ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = _active != null;
    }

    private void SelectPane(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) {
        if (History == null || RunHint == null) {
            return;
        }
        UpdateActionBar();
        FrameworkElement[] panes = [ActionPane, CodePane, WorkflowPane, AssistantPane, TaskPane, History];
        for (int i = 0; i < panes.Length; i++) {
            panes[i].Visibility = i == Pane ? Visibility.Visible : Visibility.Collapsed;
        }
        if (Pane == 1) {
            Generate(null, new RoutedEventArgs());
        }
    }

    private void UpdateWorkState() {
        bool idle = _active == null;
        InspectMode.IsEnabled = DemoMode.IsEnabled = AllowActions.IsEnabled = idle;
        Elements.IsEnabled = Pages.IsEnabled = idle;
        TargetPanel.IsHitTestVisible = PaneContent.IsHitTestVisible = ActionBar.IsHitTestVisible = idle;
        WindowList.IsEnabled = idle && !_demo;
        UpdateActionBar();
    }

    private async void Work(Func<Task> action) {
        if (_active != null) {
            return;
        }
        using var operation = new CancellationTokenSource();
        _active = operation;
        UpdateWorkState();
        Status.Text = "Working…";
        try {
            await action();
        } catch (OperationCanceledException) {
            Report("Stopped.");
        } catch (Exception ex) {
            Report(ex is CommandLineException ? ex.Message : "Operation unavailable. Refresh the target and check permissions.");
        } finally {
            _active = null;
            UpdateWorkState();
            var next = _pendingInspection;
            _pendingInspection = null;
            next?.Invoke();
        }
    }

    private void Report(string message) {
        Status.Text = message;
        _log?.Invoke(message);
        History.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}   {message}");
        if (History.Items.Count > 64) {
            History.Items.RemoveAt(64);
        }
    }

    private void Cancel(object sender, RoutedEventArgs args) {
        _active?.Cancel();
        Status.Text = "Stop requested. A dispatched action may still complete.";
    }

    private void ClearTarget() {
        _loaded = false;
        AllowActions.IsOn = false;
        _owner = null;
        _changing = true;
        WindowList.ItemsSource = Elements.ItemsSource = Result.ItemsSource = null;
        _changing = false;
        Count.Text = "Controls";
        Target.Text = "Choose a control";
        Details.Text = "Select a target on the left.";
    }

    private void LoadSample() {
        // Bind our controls directly. Preview, highlight and execution still resolve live UIA selectors.
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        _owner = new AppWindow($"0x{Self.ToInt64():X}", (uint)process.Id, process.ProcessName);
        var origin = new MonitorNativeMethods.POINT();
        if (!MonitorNativeMethods.ClientToScreen(Self, ref origin)) {
            throw new CommandLineException("Sample window bounds unavailable.");
        }
        AppElement Describe(Control control, string type) {
            double scale = control.XamlRoot.RasterizationScale;
            var point = control.TransformToVisual(control.XamlRoot.Content).TransformPoint(new Windows.Foundation.Point());
            return new AppElement(null, Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(control),
                "UiAutomation", control.GetType().Name, type,
                origin.x + (int)Math.Round(point.X * scale), origin.y + (int)Math.Round(point.Y * scale),
                (int)Math.Round(control.ActualWidth * scale), (int)Math.Round(control.ActualHeight * scale), control.IsEnabled, true);
        }
        var items = new[] { Describe(SampleName, "Edit"), Describe(SampleSave, "Button") };
        Elements.ItemsSource = Result.ItemsSource = items;
        Count.Text = "2 controls";
        Elements.SelectedItem = items[1];
        _loaded = true;
        Report("Ready to preview. No action sent.");
    }

    private async Task LoadWindows(IntPtr handle, MonitorNativeMethods.POINT? point = null, uint? expectedProcess = null) {
        ClearTarget();
        IntPtr self = Self;
        var available = await Task.Run(() => handle != IntPtr.Zero
            ? new[] { AppInventory.Owner(handle, _ => true) }
            : AppInventory.List(_ => true).Where(w => w.ProcessId != Environment.ProcessId).ToArray());
        _active!.Token.ThrowIfCancellationRequested();
        if (expectedProcess.HasValue && available.Single().ProcessId != expectedProcess) {
            throw new CommandLineException("Window owner changed. Inspect again.");
        }
        if (handle == self || available.Any(w => w.ProcessId == Environment.ProcessId)) {
            throw new CommandLineException("Pick a window outside the inspector.");
        }
        _changing = true;
        WindowList.ItemsSource = available;
        WindowList.SelectedIndex = available.Length == 1 ? 0 : -1;
        _changing = false;
        await LoadElements(point);
        _loaded = true;
    }

    private async Task LoadElements(MonitorNativeMethods.POINT? point = null) {
        AllowActions.IsOn = false;
        _owner = WindowList.SelectedItem as AppWindow;
        Target.Text = "Choose a control";
        Details.Text = "Select a target on the left.";
        Elements.ItemsSource = Result.ItemsSource = null;
        Count.Text = "Controls";
        if (_owner == null) {
            Report("Select a window or choose Pick and point at a control.");
            return;
        }
        IntPtr handle = Handle;
        var token = _active!.Token;
        var inventory = await Task.Run(() => AppInventory.Read(handle, _ => true, _owner), token);
        token.ThrowIfCancellationRequested();
        var items = inventory.Elements;
        Elements.ItemsSource = Result.ItemsSource = items;
        Count.Text = $"{items.Length} controls" + (inventory.Truncated || inventory.ProviderTimedOut ? "  •  Partial" : "") +
            (inventory.Ambiguous > 0 ? $"  •  {inventory.Ambiguous} ambiguous IDs omitted" : "");
        Elements.SelectedItem = point is { } p
            ? items.Where(e => e.Width > 0 && e.Height > 0 && p.x >= e.Left && p.x < (long)e.Left + e.Width &&
                p.y >= e.Top && p.y < (long)e.Top + e.Height).OrderBy(e => (long)e.Width * e.Height).FirstOrDefault()
            : items.FirstOrDefault(e => e.AutomationId == "SampleSave") ?? items.FirstOrDefault();
        Report(Elements.SelectedItem == null ? "No matching control. Choose another target." : "Ready to preview. No action sent.");
    }

    private void SelectWindow(object sender, SelectionChangedEventArgs args) {
        if (!_changing && IsLoaded) {
            Work(() => LoadElements());
        }
    }

    private void Refresh(object sender, RoutedEventArgs args) => Work(() => LoadWindows(IntPtr.Zero));

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(MonitorNativeMethods.POINT point);

    private void Pick(object sender, RoutedEventArgs args) => Work(async () => {
        ClearTarget();
        for (int i = 3; i > 0; i--) {
            Status.Text = $"Point at the desired control. Picking in {i}…";
            await Task.Delay(1000, _active!.Token);
        }
        var (window, point) = WindowDpiContext.Execute(() => {
            if (!MonitorNativeMethods.GetCursorPos(out var cursor)) {
                throw new CommandLineException("Pointer unavailable.");
            }
            return (MonitorNativeMethods.GetAncestor(WindowFromPoint(cursor), MonitorNativeMethods.GA_ROOT), cursor);
        });
        if (window == IntPtr.Zero) {
            throw new CommandLineException("No window at this point.");
        }
        await LoadWindows(window, point);
    });

    private void SelectElement(object sender, SelectionChangedEventArgs args) {
        var target = Elements.SelectedItem as AppElement;
        Target.Text = target?.ToString() ?? "Choose a control";
        Details.Text = target == null ? "Select a target on the left." :
            $"{target.Provider}   ·   {target.ClassName}   ·   {target.Width} × {target.Height} at ({target.Left}, {target.Top})   ·   {_owner?.WindowHandle}";
        Result.SelectedItem = target;
        if (target != null) {
            Elements.ScrollIntoView(target);
        }
        Replacement.Text = "";
        Expected.Text = "";
        Operation.SelectedIndex = target?.AutomationId == "SampleName" && _demo ? 1 : 0;
        Expectation.SelectedIndex = Operation.SelectedIndex == 1 ? 4 : 1;
        if (_demo) {
            Replacement.Text = Expected.Text = "Contoso";
        }
        if (Pane == 1) {
            Generate(null, args);
        }
    }

    private void Configure(object sender, SelectionChangedEventArgs args) {
        if (Replacement != null && Expected != null) {
            Replacement.Visibility = Operation.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            Expected.Visibility = Expectation.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void SaveSample(object sender, RoutedEventArgs args) {
        SampleStatus.Text = "Sample project  /  Saved";
        SampleSave.IsEnabled = false;
    }

    private void ResetSample(object sender, RoutedEventArgs args) {
        SampleName.Text = "Northwind";
        SampleStatus.Text = "Sample project  /  Unsaved";
        SampleSave.IsEnabled = true;
    }
}
