using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace DesktopManager.Cli;

internal partial class AutomationWindow : Window {
    private readonly bool _demo;
    private readonly bool _preview;
    private readonly IntPtr _initial;
    private readonly DesktopAutomationService _service = new();
    private AppWindow? _owner;
    private CancellationTokenSource? _active;
    private bool _changing;
    private IntPtr Self => new WindowInteropHelper(this).Handle;
    private IntPtr Handle => DesktopHandleParser.Parse(_owner?.WindowHandle ?? throw new CommandLineException("Select a window."));
    private AppElement Selected => Elements.SelectedItem as AppElement ?? throw new CommandLineException("Select an element.");

    internal static int Run(CommandLineArguments args, bool demo) {
        if (args.GetCommandPart(1) != null || args.OptionNames.Any(key =>
            (key != "preview" && (demo || key != "window-handle")) || args.GetOptions(key).Count != 1)) {
            throw new CommandLineException("Use demo [--preview] or inspect [--window-handle <hwnd>] [--preview].");
        }
        var initial = args.GetOption("window-handle") is string h ? DesktopHandleParser.Parse(h) : IntPtr.Zero;
        if (initial == IntPtr.Zero && args.HasFlag("window-handle")) {
            throw new CommandLineException("Invalid window handle.");
        }
        new AutomationWindow(demo, args.HasFlag("preview"), initial).ShowDialog();
        return 0;
    }

    internal AutomationWindow(bool demo, bool preview, IntPtr initial) {
        _demo = demo;
        _preview = preview;
        _initial = initial;
        InitializeComponent();
        Mode.Text = preview ? "Preview only" : "Background actions";
        ApplyButton.IsEnabled = RunSteps.IsEnabled = !preview;
        if (demo) {
            Title = "DesktopManager • Interactive demo";
            Heading.Text = "Interactive demo";
            Guide.Text = preview ? "Select Preview to check Save without changing the sample." :
                "Preview Save, then run it in the background. A disabled Save button confirms success.";
            Sample.Visibility = Visibility.Visible;
            Pickers.Visibility = Visibility.Collapsed;
            Windows.IsEnabled = false;
        }
        Loaded += (_, _) => Work(() => LoadWindows(_demo ? Self : _initial));
        Closing += (_, args) => {
            if (_active != null) {
                _active.Cancel();
                args.Cancel = true;
                Status.Text = "Stopping. Wait for the operation to finish before closing.";
            } else {
                args.Cancel = !MayDiscard();
            }
        };
        Pages.SelectionChanged += (_, e) => {
            if (e.Source == Pages && Pages.SelectedIndex == 1) {
                Generate(null, e);
            }
        };
    }

    private async void Work(Func<Task> action) {
        if (_active != null) {
            return;
        }
        using var operation = new CancellationTokenSource();
        _active = operation;
        Workspace.IsEnabled = false;
        Stop.IsEnabled = true;
        Status.Text = "Working…";
        try {
            await action();
        } catch (OperationCanceledException) {
            Report("Stopped.");
        } catch (Exception ex) {
            Report(ex is CommandLineException ? ex.Message : "Operation unavailable. Refresh the target and check permissions.");
        } finally {
            _active = null;
            Stop.IsEnabled = false;
            Workspace.IsEnabled = true;
        }
    }

    private void Report(string message) {
        Status.Text = message;
        History.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}   {message}");
        if (History.Items.Count > 64) {
            History.Items.RemoveAt(64);
        }
    }

    private void Cancel(object sender, RoutedEventArgs args) {
        _active?.Cancel();
        Status.Text = "Stop requested. A dispatched action may still complete.";
    }

    private async Task LoadWindows(IntPtr handle, MonitorNativeMethods.POINT? point = null) {
        IntPtr self = Self;
        var available = await Task.Run(() => _demo || handle != IntPtr.Zero
            ? new[] { AppInventory.Owner(handle, _ => true) }
            : AppInventory.List(_ => true).Where(w => DesktopHandleParser.Parse(w.WindowHandle) != self).ToArray());
        if (!_demo && handle == self) {
            throw new CommandLineException("Pick a window outside the inspector.");
        }
        _changing = true;
        Windows.ItemsSource = available;
        Windows.SelectedIndex = available.Length == 1 ? 0 : -1;
        _changing = false;
        await LoadElements(point);
    }

    private async Task LoadElements(MonitorNativeMethods.POINT? point = null) {
        _owner = Windows.SelectedItem as AppWindow;
        Target.Text = "Choose a control";
        Details.Text = "Select a target on the left.";
        Elements.ItemsSource = Result.ItemsSource = null;
        Count.Text = "Controls";
        if (_owner == null) {
            Report("Select a window or choose Pick and point at a control.");
            return;
        }
        IntPtr handle = Handle;
        var inventory = await Task.Run(() => AppInventory.Read(handle, _ => true, _owner));
        _active!.Token.ThrowIfCancellationRequested();
        var items = inventory.Elements.Where(e => !_demo || e.AutomationId is "SampleSave" or "SampleName").ToArray();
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
        Replacement.Clear();
        Expected.Clear();
        Operation.SelectedIndex = target?.AutomationId == "SampleName" && _demo ? 1 : 0;
        Expectation.SelectedIndex = Operation.SelectedIndex == 1 ? 4 : 1;
        if (_demo) {
            Replacement.Text = Expected.Text = "Contoso";
        }
        if (Pages.SelectedIndex == 1) {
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
