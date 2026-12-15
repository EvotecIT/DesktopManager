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

    private static string ReportTiming(string name, CommandMeasurements result, bool online) {
        string first = result.First.Correct ? $"{result.First.Total:F1} ms" : "incorrect";
        string counts = $"{result.Correct}/{result.Samples} correct · {result.WrongTargets} wrong targets";
        if (online) { counts += $" · {result.UnexpectedAccepts} unexpected accepts"; }
        string warm = result.WarmSamples == 0 ? "No correct warm samples" :
            $"Warm median {result.MedianTotal:F1} ms · P95 {result.P95Total:F1} ms";
        string plan = online || result.WarmSamples == 0 ? "" : $" · Plan {result.MedianPlan:F1} ms";
        return $"{name}   ·   {counts}\nFirst {first}{plan}\n{warm}";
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
            var online = new Button { Content = "Test IntelligenceX" };
            var stop = new Button { Content = "Stop", Visibility = Visibility.Collapsed };
            const string choose = "Choose a test. Neither test changes your windows.";
            var status = Label(choose);
            var report = Label("");
            report.Visibility = Visibility.Collapsed;
            report.IsTextSelectionEnabled = true;
            var samples = new Expander {
                Header = "View the six sample requests",
                Content = Label(string.Join("\n\n", AssistantBenchmark.Examples.Select(t => t.Prompt))),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var choices = new StackPanel { Spacing = 10, Children = {
                Label("Time window moves and text edits on a private Windows desktop. Each result includes a check that the change worked."),
                local,
                Label("The IntelligenceX test sends six English and Polish examples and the command vocabulary to ChatGPT. It scores suggestions without running them. Account limits may apply."),
                samples, online
            } };
            var back = new Button { Content = "Back to tests", Visibility = Visibility.Collapsed };
            back.Click += (_, _) => {
                back.Visibility = Visibility.Collapsed;
                choices.Visibility = Visibility.Visible;
                report.Text = "";
                report.Visibility = Visibility.Collapsed;
                status.Text = choose;
            };
            var body = new StackPanel { Spacing = 10, Children = { status, stop, report, back, choices } };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "Command benchmarks",
                Content = new ScrollViewer { Content = body, MaxHeight = 490, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                CloseButtonText = "Close", DefaultButton = ContentDialogButton.None
            };
            var stopped = new Stopwatch();
            stop.Click += (_, _) => {
                if (_benchmarkRun == null) { return; }
                stopped.Restart();
                stop.IsEnabled = false;
                status.Text = "Stopping…";
                _benchmarkRun.Cancel();
            };
            async Task Measure(bool useAssistant) {
                if (closed || _benchmarkRun != null) { return; }
                using var run = new CancellationTokenSource();
                _benchmarkRun = run;
                choices.Visibility = Visibility.Collapsed;
                samples.IsExpanded = false;
                stop.Visibility = Visibility.Visible;
                stop.IsEnabled = true;
                stopped.Reset();
                report.Text = "";
                status.Text = useAssistant ? "Starting IntelligenceX…" : "Measuring local actions…";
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
                        report.Text = ReportTiming("IntelligenceX", result, true);
                        status.Text = "Request to parsed reply. First includes starting PowerShell.";
                    } else {
                        var progress = new Progress<string>(value => {
                            if (!closed && _benchmarkRun == run && !run.IsCancellationRequested) {
                                status.Text = $"Completed {value.ToLowerInvariant()}…";
                            }
                        });
                        var reports = await LocalActionBenchmark.Run(progress, run.Token);
                        run.Token.ThrowIfCancellationRequested();
                        status.Text = "Times include verification. Plan shows the warm median for lookup and preparation.";
                        report.Text = string.Join("\n\n", reports.Select(t => ReportTiming(t.Name, t.Report, false)));
                    }
                } catch (OperationCanceledException) when (run.IsCancellationRequested) {
                    if (!closed && !_exitRequested) { status.Text = $"Stopped in {stopped.ElapsedMilliseconds} ms."; }
                } catch (Exception ex) {
                    if (!closed && !_exitRequested) {
                        status.Text = useAssistant ? AssistantError(ex) : "Could not complete the isolated test. Check Diagnostics.";
                        if (!useAssistant) { AddLog($"Local benchmark failed. {ex.GetBaseException().Message}", true); }
                    }
                } finally {
                    _benchmarkRun = null;
                    _assistant = null;
                    if (!closed && !_exitRequested) {
                        if (report.Text.Length > 0) {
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
