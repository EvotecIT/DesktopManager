using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace DesktopManager.Cli;

internal partial class AutomationWindow {
    private readonly List<ControlStep> _steps = new();
    private AppWindow? _recordedWindow;
    private bool _unsaved;

    private bool MayDiscard() => !_unsaved || MessageBox.Show(this, "Discard unsaved workflow steps?",
        "DesktopManager", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private ControlWorkflow CurrentFlow => new(1, _steps.ToArray());

    private DesktopControlActionRequest Request(bool execute) {
        if (execute && _preview) {
            throw new CommandLineException("Preview only.");
        }
        var target = Selected;
        var result = Result.SelectedItem as AppElement ?? throw new CommandLineException("Select a result control.");
        var request = new DesktopControlActionRequest {
            WindowHandle = Handle,
            Mode = execute ? DesktopInteractionMode.Background : DesktopInteractionMode.Preview,
            Action = Operation.SelectedIndex == 1 ? DesktopControlAction.SetText : DesktopControlAction.Invoke,
            Text = Operation.SelectedIndex == 1 ? Replacement.Text : null,
            ExpectedEnabled = Expectation.SelectedIndex switch { 0 => true, 1 => false, _ => null },
            ExpectedChecked = Expectation.SelectedIndex switch { 2 => true, 3 => false, _ => null },
            ExpectedText = Expectation.SelectedIndex == 4 ? Expected.Text : null,
            AutomationId = target.AutomationId,
            ControlHandle = target.AutomationId == null ? target.Select(Handle).ControlHandle : IntPtr.Zero
        };
        if (target != result) {
            request.ResultAutomationId = result.AutomationId;
            request.ResultHandle = result.AutomationId == null ? result.Select(Handle).ControlHandle : IntPtr.Zero;
        }
        return request;
    }

    private void Highlight(object sender, RoutedEventArgs args) => Work(Outline);
    private void Preview(object sender, RoutedEventArgs args) => Work(() => Perform(false));
    private void Apply(object sender, RoutedEventArgs args) => Work(() => Perform(true));

    private async Task Outline() {
        var request = Request(false);
        var selector = new DesktopControlSelector(Handle, request.ControlHandle, request.AutomationId);
        var owner = _owner!;
        var token = _active!.Token;
        bool shown = await Task.Run(() => {
            var state = _service.ResolveControl(selector, name => name == owner.ProcessName).State;
            return !token.IsCancellationRequested && state?.ProcessId == owner.ProcessId && ElementHighlight.Show(state);
        });
        Report(shown ? "Selection highlighted." : "Visible bounds unavailable.");
    }

    private async Task Perform(bool execute) {
        var owner = _owner ?? throw new CommandLineException("Select a window.");
        var request = Request(execute);
        var token = _active!.Token;
        bool record = execute && Recording.IsChecked == true;
        if (record && (_steps.Count >= 16 || request.AutomationId == null || request.ResultHandle != IntPtr.Zero ||
            (_steps.Count > 0 && _recordedWindow != owner))) {
            throw new CommandLineException("Recording needs unique automation IDs, one window and at most 16 steps. Clear or stop recording first.");
        }
        var result = await Task.Run(() => _service.PerformControlAction(request, name => name == owner.ProcessName, owner.ProcessId, token));
        if (record && result.Verified) {
            _unsaved = true;
            _recordedWindow = owner;
            string suffix = (_steps.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string? text = request.Text == null ? null : "input" + suffix;
            string? expected = request.ExpectedText == null ? null :
                request.Text == request.ExpectedText ? text : "expected" + suffix;
            _steps.Add(new ControlStep(request.AutomationId!, text == null ? "invoke" : "set-text", text,
                request.ResultAutomationId, expected, request.ExpectedChecked, request.ExpectedEnabled));
            Flow.Text = JsonSerializer.Serialize(CurrentFlow, ControlWorkflow.Format);
        }
        string message = result.Outcome == "preview"
            ? $"Preview  ·  Direct {request.Action} supported. " + (result.MatchedBefore ? "Expected state already present." : "No action sent.")
            : $"{request.Action}  ·  {result.Outcome}" + (result.Reason == null ? "" : $"  ·  {result.Reason}");
        Report(message + (record && result.Verified ? $"  ·  Recorded step {_steps.Count}" : ""));
    }

    private void Generate(object? sender, RoutedEventArgs args) {
        if (!IsLoaded || Snippet == null) {
            return;
        }
        Snippet.Text = Elements.SelectedItem == null || Result.SelectedItem == null ? "Select a control." : ActionSnippet.Create(Request(false), CodeLanguage.SelectedIndex);
    }

    private void SaveFlow(object sender, RoutedEventArgs args) => Work(() => {
        if (_steps.Count == 0) {
            throw new CommandLineException("Record an action first.");
        }
        var dialog = new SaveFileDialog { Filter = "Workflow (*.json)|*.json", FileName = "workflow.json" };
        if (dialog.ShowDialog(this) == true) {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(CurrentFlow, ControlWorkflow.Format));
            _unsaved = false;
            Report("Workflow saved without parameter values.");
        } else {
            Report("Save cancelled.");
        }
        return Task.CompletedTask;
    });

    private void ClearFlow(object sender, RoutedEventArgs args) {
        if (MayDiscard()) {
            ResetRecording();
            Report("Recording cleared.");
        }
    }

    private void ResetRecording() {
        _unsaved = false;
        _recordedWindow = null;
        _steps.Clear();
        Flow.Clear();
        Bindings.Text = "{}";
    }

    private void OpenFlow(object sender, RoutedEventArgs args) => Work(() => {
        var dialog = new OpenFileDialog { Filter = "Workflow (*.json)|*.json" };
        if (dialog.ShowDialog(this) == true) {
            var flow = ControlWorkflow.Open(File.ReadAllText(dialog.FileName));
            if (!MayDiscard()) {
                Report("Kept the current recording.");
                return Task.CompletedTask;
            }
            ResetRecording();
            Recording.IsChecked = false;
            _steps.AddRange(flow.Steps);
            Flow.Text = JsonSerializer.Serialize(flow, ControlWorkflow.Format);
            Report("Review the steps and supply any named parameters before preview.");
        } else {
            Report("Open cancelled.");
        }
        return Task.CompletedTask;
    });

    private void PreviewSteps(object sender, RoutedEventArgs args) => Work(() => Replay(false));
    private void Play(object sender, RoutedEventArgs args) => Work(() => Replay(true));

    private async Task Replay(bool execute) {
        if (execute && _preview) {
            throw new CommandLineException("Preview only.");
        }
        var owner = _owner ?? throw new CommandLineException("Select a window.");
        var values = ControlWorkflow.Parse<Dictionary<string, string>>(Bindings.Text);
        var requests = CurrentFlow.Bind(Handle, execute ? DesktopInteractionMode.Background : DesktopInteractionMode.Preview, values);
        if (_demo && requests.Any(r => r.AutomationId is not ("SampleSave" or "SampleName") ||
            r.ResultAutomationId is not (null or "SampleSave" or "SampleName"))) {
            throw new CommandLineException("The demo only accepts sample controls.");
        }
        if (execute && MessageBox.Show(this, $"Run {requests.Length} steps on {owner}?", "Confirm workflow",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) {
            Report("Playback cancelled.");
            return;
        }
        var token = _active!.Token;
        var run = await Task.Run(() => ControlWorkflow.Execute(requests, name => name == owner.ProcessName, owner.ProcessId, token));
        Report($"Workflow  ·  {run.Status}  ·  {run.Steps.Count}/{requests.Length} steps  {run.Steps.LastOrDefault()?.Reason}");
    }
}
