using DesktopManager.Cli;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopManager.App;

public sealed partial class AutomationPanel {
    private TaskCompletionSource<bool>? _approval;

    private void BeginTask(object sender, RoutedEventArgs args) => Work(RunTask);
    private void Approve(object sender, RoutedEventArgs args) => _approval?.TrySetResult(true);
    private void Decline(object sender, RoutedEventArgs args) => _approval?.TrySetResult(false);

    private async Task RunTask() {
        string goal = Goal.Text.Trim();
        if (_demo) {
            throw new CommandLineException("Choose another window. The demo has its own controls.");
        }
        if (goal.Length == 0) {
            throw new CommandLineException("Describe the goal first.");
        }
        if (_preview) {
            throw new CommandLineException("Turn on Allow background actions to start a task.");
        }
        var owner = _owner ?? throw new CommandLineException("Select a window.");
        var token = _active!.Token;
        TaskLog.Children.Clear();
        var clock = Stopwatch.StartNew();
        var waiting = new Stopwatch();
        using var assistant = new DesktopCommandAssistant();
        var task = new BackgroundTask(new BackgroundTaskWindow(Handle, owner.ProcessId, line => DispatcherQueue.TryEnqueue(() => AddTaskLine(line))),
            async (request, cancel) => {
                Status.Text = "Choosing the next step…";
                waiting.Start();
                try {
                    return await assistant.NextStep(request, cancel);
                } finally {
                    waiting.Stop();
                    Status.Text = "Working in the background…";
                }
            }, AskForStep, AddTaskLine);
        try {
            var report = await task.Run(goal, () => AskEveryStep.IsChecked != false, token);
            AddTaskLine((report.Finished ? "Finished  ·  " : "Stopped  ·  ") + report.Message);
            // The log is kept on disk. Goals, typed text and window content stay in this list.
            Report($"Task {(report.Finished ? "finished" : "stopped")} after {report.Steps} steps in {clock.Elapsed.TotalSeconds:F0} s. " +
                $"ChatGPT took {waiting.Elapsed.TotalSeconds:F0} s.");
        } catch (Exception ex) when (!token.IsCancellationRequested) {
            string message = MainWindow.AssistantError(ex);
            AddTaskLine("Stopped  ·  " + message);
            Report("Task stopped. " + message);
        }
    }

    private void AddTaskLine(string text) {
        TaskLog.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        PaneContent.UpdateLayout();
        PaneContent.ChangeView(null, PaneContent.ScrollableHeight, null);
    }

    private async Task<bool> AskForStep(string label, CancellationToken token) {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = token.Register(() => answer.TrySetCanceled(token));
        _approval = answer;
        ApprovalText.Text = label + "?";
        Approval.Visibility = Visibility.Visible;
        ApprovalScroll.ChangeView(null, 0, null, disableAnimation: true);
        Status.Text = "Waiting for your answer.";
        // Someone working in another window sees the taskbar button flash. Nothing comes to the front.
        var flash = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = Self, Flags = 2 | 12, Count = uint.MaxValue };
        FlashWindowEx(ref flash);
        try {
            bool approved = await answer.Task;
            Status.Text = "Working in the background…";
            return approved;
        } finally {
            _approval = null;
            Approval.Visibility = Visibility.Collapsed;
            flash.Flags = 0;
            FlashWindowEx(ref flash);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo {
        internal uint Size;
        internal IntPtr Window;
        internal uint Flags;
        internal uint Count;
        internal uint Timeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
