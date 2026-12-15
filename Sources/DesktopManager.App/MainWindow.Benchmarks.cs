using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private CancellationTokenSource? _benchmarkRun;

    private static string AssistantError(Exception error) => error switch {
        AssistantLoginException => "Sign in to ChatGPT again through IntelligenceX, then retry.",
        OperationCanceledException => "IntelligenceX timed out. Try again.",
        InvalidDataException => "IntelligenceX returned an unsupported reply. Try a single action.",
        _ => "IntelligenceX unavailable. Check PowerShell 7, Invoke-IntelligenceXChat and your ChatGPT login."
    };

    private static Grid BenchmarkTable(IEnumerable<(string Name, CommandMeasurements Report)> rows, bool online) {
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 5, MinWidth = 316 };
        string[] columns = online ? ["First", "Median", "Slowest"] : ["First", "Plan", "Median", "Slowest"];
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Cell(int index, string text, string? heading = null) {
            var cell = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Stretch,
                TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            if (heading == null) {
                cell.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            } else {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cell, $"{heading}, {columns[index]}, {text}{(text is "—" or "Miss" ? "" : " milliseconds")}");
            }
            Grid.SetColumn(cell, index);
            Grid.SetRow(cell, grid.RowDefinitions.Count - 1);
            grid.Children.Add(cell);
        }
        for (int i = 0; i < columns.Length; i++) {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Cell(i, columns[i]);
        }

        foreach (var (name, result) in rows) {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string counts = $"{result.Correct}/{result.Samples} correct · {result.WrongTargets} wrong targets";
            if (online) { counts += $" · {result.UnexpectedAccepts} unexpected accepts"; }
            var caption = new StackPanel { Margin = new Thickness(0, 5, 0, 0), Children = {
                new TextBlock { Text = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                new TextBlock { Text = $"{counts} · {result.WarmSamples} warm", TextWrapping = TextWrapping.Wrap }
            } };
            Grid.SetColumnSpan(caption, columns.Length);
            Grid.SetRow(caption, grid.RowDefinitions.Count - 1);
            grid.Children.Add(caption);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string Value(double? ms) => ms.HasValue ? $"{ms:F1}" : "—";
            Cell(0, result.First.Correct ? Value(result.First.Total) : "Miss", name);
            if (!online) { Cell(1, Value(result.MedianPlan), name); }
            Cell(columns.Length - 2, Value(result.MedianTotal), name);
            // With at most twelve warm trials the nearest-rank 95th percentile is the maximum.
            Cell(columns.Length - 1, Value(result.P95Total), name);
        }
        return grid;
    }

    private async void OpenBenchmarks(object sender, RoutedEventArgs args) {
        if (_commandOpen || _benchmarkRun != null) { return; }
        _commandOpen = true;
        bool closed = false;
        try {
            TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
            var local = new Button { Content = "Run local benchmark", Style = (Style)Shell.Resources["ConfirmAction"],
                HorizontalAlignment = HorizontalAlignment.Left, Background = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["AccentFillColorDefaultBrush"],
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["TextOnAccentFillColorPrimaryBrush"] };
            var crossApp = new Button { Content = "Run cross-app benchmark" };
            var online = new Button { Content = "Test IntelligenceX" };
            var stop = new Button { Content = "Stop", Visibility = Visibility.Collapsed };
            const string choose = "Choose a test. Your windows stay untouched.";
            var status = Label(choose);
            var report = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
            var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
            var samples = new Expander {
                Header = "View the six sample requests",
                Content = Label(string.Join("\n\n", AssistantBenchmark.Examples.Select(t => t.Prompt))),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var choices = new StackPanel { Spacing = 10, Children = {
                new TextBlock { Text = "On this PC", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                Label("Move a sample window and edit text on a private desktop. Each action includes verification."),
                local,
                Label("Find two sample apps on a private desktop, transfer text and verify both editors. The second test also moves the receiving window."),
                crossApp,
                new TextBlock { Text = "IntelligenceX (online)", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                Label("Send six English and Polish examples and a fixed command list to ChatGPT. No window titles, layouts or monitor details are sent. Suggestions never run. Account limits may apply."),
                samples, warning, online
            } };
            var back = new Button { Content = "Back to tests", Visibility = Visibility.Collapsed };
            back.Click += (_, _) => {
                back.Visibility = Visibility.Collapsed;
                choices.Visibility = Visibility.Visible;
                report.Content = null;
                report.Visibility = Visibility.Collapsed;
                status.Text = choose;
            };
            var body = new StackPanel { Spacing = 10, Children = { status, stop, report, back, choices } };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "Command benchmarks",
                Content = new ScrollViewer { Content = body, MaxHeight = 490, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                CloseButtonText = "Close benchmarks", DefaultButton = ContentDialogButton.None
            };
            var stopped = new Stopwatch();
            stop.Click += (_, _) => {
                if (_benchmarkRun == null) { return; }
                stopped.Restart();
                stop.IsEnabled = false;
                status.Text = "Stopping…";
                _benchmarkRun.Cancel();
            };
            async Task Measure(bool useAssistant, bool cross = false) {
                if (closed || _benchmarkRun != null) { return; }
                using var run = new CancellationTokenSource();
                _benchmarkRun = run;
                choices.Visibility = Visibility.Collapsed;
                warning.IsOpen = false;
                samples.IsExpanded = false;
                stop.Visibility = Visibility.Visible;
                stop.IsEnabled = true;
                stopped.Reset();
                report.Content = null;
                status.Text = useAssistant ? "Starting IntelligenceX…" : cross ? "Starting two sample apps…" : "Measuring local actions…";
                try {
                    if (useAssistant) {
                        using var host = new DesktopCommandAssistant();
                        _assistant = host;
                        var progress = new Progress<int>(index => {
                            if (!closed && _benchmarkRun == run && !run.IsCancellationRequested) {
                                status.Text = $"Request {index} of {AssistantBenchmark.Examples.Length}…";
                            }
                        });
                        var result = await AssistantBenchmark.Run(host, progress, run.Token);
                        run.Token.ThrowIfCancellationRequested();
                        report.Content = BenchmarkTable(new[] { (Name: "IntelligenceX", Report: result) }, true);
                        status.Text = "Time from request to parsed reply in milliseconds. First includes PowerShell startup. Warm times count correct replies only.";
                    } else {
                        var progress = new Progress<string>(value => {
                            if (!closed && _benchmarkRun == run && !run.IsCancellationRequested) {
                                status.Text = $"Completed {value.ToLowerInvariant()}…";
                            }
                        });
                        var reports = cross ? await CrossAppBenchmark.Run(progress, run.Token) : await LocalActionBenchmark.Run(progress, run.Token);
                        run.Token.ThrowIfCancellationRequested();
                        status.Text = cross
                            ? "Times in milliseconds include discovery and verification. Sample app startup is excluded. Plan shows median preparation time, including discovery. Warm times count correct runs only."
                            : "Times in milliseconds include verification. First may include startup. Warm times count correct runs only. Plan is the median time spent preparing the action.";
                        report.Content = BenchmarkTable(reports, false);
                    }
                } catch (OperationCanceledException) when (run.IsCancellationRequested) {
                    if (!closed && !_exitRequested) { status.Text = $"Stopped in {stopped.ElapsedMilliseconds} ms."; }
                } catch (Exception ex) {
                    if (!closed && !_exitRequested) {
                        if (useAssistant) {
                            status.Text = choose;
                            warning.Message = AssistantError(ex);
                            warning.IsOpen = true;
                        } else {
                            status.Text = "Could not complete the isolated test. Check Diagnostics.";
                            AddLog($"Local benchmark failed. {ex.GetBaseException().Message}", true);
                        }
                    }
                } finally {
                    _benchmarkRun = null;
                    _assistant = null;
                    if (!closed && !_exitRequested) {
                        if (report.Content != null) {
                            report.Visibility = Visibility.Visible;
                            back.Visibility = Visibility.Visible;
                        } else {
                            choices.Visibility = Visibility.Visible;
                        }
                        stop.Visibility = Visibility.Collapsed;
                    }
                }
            }
            local.Click += async (_, _) => await Measure(false);
            crossApp.Click += async (_, _) => await Measure(false, true);
            online.Click += async (_, _) => await Measure(true);
            void End() {
                closed = true;
                _benchmarkRun?.Cancel();
            }
            dialog.Closing += (_, _) => End();
            _commandsDialog = dialog;
            try {
                await dialog.ShowAsync();
            } finally {
                End();
            }
        } catch (Exception) {
            AddLog("Close other dialogs before opening benchmarks.", true);
        } finally {
            _commandsDialog = null;
            _commandOpen = false;
        }
    }
}
