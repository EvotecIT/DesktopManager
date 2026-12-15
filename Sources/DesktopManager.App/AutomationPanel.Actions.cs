using DesktopManager.Cli;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Windows.Storage.Pickers;
using AppWindow = DesktopManager.Cli.AppWindow;

namespace DesktopManager.App;

public sealed partial class AutomationPanel {
    private readonly List<ControlStep> _steps = new();
    private AppWindow? _recordedWindow;
    private bool _unsaved;

    private async Task<bool> Confirm(string title, string message, string action) {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = title, Content = message,
            CloseButtonText = "Cancel", PrimaryButtonText = action, DefaultButton = ContentDialogButton.Close };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task<bool> MayDiscard() => !_unsaved ||
        await Confirm("Discard unsaved workflow steps?", "Save a copy to keep this recording.", "Discard");

    private ControlWorkflow CurrentFlow => new(1, _steps.ToArray());

    private void ValidateScope(DesktopControlActionRequest request) {
        if (_owner == null || request.WindowHandle != Handle ||
            (request.WindowHandle == Self) != _demo || (_owner.ProcessId == Environment.ProcessId) != _demo) {
            throw new CommandLineException("Select the target window again.");
        }
        if (_demo && (request.ControlHandle != IntPtr.Zero || request.ResultHandle != IntPtr.Zero ||
            request.AutomationId is not ("SampleSave" or "SampleName") ||
            request.ResultAutomationId is not (null or "SampleSave" or "SampleName"))) {
            throw new CommandLineException("The demo only accepts sample controls.");
        }
    }

    private DesktopControlActionRequest Request(bool execute) {
        if (execute && _preview) {
            throw new CommandLineException("Preview only.");
        }
        var target = Selected;
        var result = Result.SelectedItem as AppElement ?? throw new CommandLineException("Select a result control.");
        var request = InspectorPlan.Create(Handle, target, result, execute, Operation.SelectedIndex, Replacement.Text,
            Expectation.SelectedIndex, Expected.Text);
        ValidateScope(request);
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
        var state = await Task.Run(() => _service.ResolveControl(selector, name => name == owner.ProcessName).State);
        token.ThrowIfCancellationRequested();
        if (state?.ProcessId != owner.ProcessId || state.IsVisible == false || state.Width < 2 || state.Height < 2) {
            Report("Visible bounds unavailable.");
            return;
        }
        Report(VisualCue.TryShow(state.Left, state.Top, state.Width, state.Height)
            ? "Selection highlighted." : "Could not show the selection outline.");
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
            _steps.Add(InspectorPlan.Record(request, _steps.Count + 1));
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
        try {
            Snippet.Text = Elements.SelectedItem == null || Result.SelectedItem == null ? "Select a control." : ActionSnippet.Create(Request(false), CodeLanguage.SelectedIndex);
        } catch (CommandLineException ex) {
            Snippet.Text = ex.Message;
        }
    }

    private void SaveFlow(object sender, RoutedEventArgs args) => Work(async () => {
        if (_steps.Count == 0) {
            throw new CommandLineException("Record an action first.");
        }
        var picker = new FileSavePicker { SuggestedFileName = "workflow" };
        picker.FileTypeChoices.Add("Workflow", new List<string> { ".json" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Self);
        var file = await picker.PickSaveFileAsync();
        if (file == null) {
            Report("Save cancelled.");
            return;
        }
        await Windows.Storage.FileIO.WriteTextAsync(file, JsonSerializer.Serialize(CurrentFlow, ControlWorkflow.Format));
        _unsaved = false;
        Report("Workflow saved without parameter values.");
    });

    private void ClearFlow(object sender, RoutedEventArgs args) => Work(async () => {
        if (await MayDiscard()) {
            ResetRecording();
            Report("Recording cleared.");
        } else {
            Report("Kept the current recording.");
        }
    });

    private void ResetRecording() {
        _unsaved = false;
        _recordedWindow = null;
        _steps.Clear();
        Flow.Text = "";
        Bindings.Text = "{}";
    }

    private void OpenFlow(object sender, RoutedEventArgs args) => Work(async () => {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Self);
        var file = await picker.PickSingleFileAsync();
        if (file == null) {
            Report("Open cancelled.");
            return;
        }
        var flow = ControlWorkflow.Open(await Windows.Storage.FileIO.ReadTextAsync(file));
        if (!await MayDiscard()) {
            Report("Kept the current recording.");
            return;
        }
        ResetRecording();
        Recording.IsChecked = false;
        _steps.AddRange(flow.Steps);
        Flow.Text = JsonSerializer.Serialize(flow, ControlWorkflow.Format);
        Report("Review the steps and supply any named parameters before preview.");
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
        foreach (var request in requests) {
            ValidateScope(request);
        }
        if (execute && !await Confirm("Run workflow?", $"Run {requests.Length} steps on {owner}?", "Run")) {
            Report("Playback cancelled.");
            return;
        }
        var token = _active!.Token;
        var run = await Task.Run(() => ControlWorkflow.Execute(requests, name => name == owner.ProcessName, owner.ProcessId, token));
        Report($"Workflow  ·  {run.Status}  ·  {run.Steps.Count}/{requests.Length} steps  {run.Steps.LastOrDefault()?.Reason}");
    }

    private void Listen(object sender, RoutedEventArgs args) => Work(() => Assist(null));
    private void Ask(object sender, RoutedEventArgs args) => Work(() => Assist(Prompt.Text));

    private async Task Assist(string? instruction) {
        if (instruction != null && string.IsNullOrWhiteSpace(instruction)) {
            throw new CommandLineException("Describe what you want to inspect.");
        }
        Status.Text = instruction == null ? "Listening for one command…" : "Waiting for IntelligenceX…";
        string command = await InspectorAssistant.Request(instruction, _active!.Token);
        _active.Token.ThrowIfCancellationRequested();
        switch (command) {
            case "preview":
                Pages.SelectedItem = Pages.Items[0];
                await Perform(false);
                break;
            case "highlight":
                await Outline();
                break;
            case "show code":
                Pages.SelectedItem = Pages.Items[1];
                Report("Showing a preview command.");
                break;
            case "show history":
                Pages.SelectedItem = Pages.Items[4];
                Report("Showing local session history.");
                break;
        }
    }
}
