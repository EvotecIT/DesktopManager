using System.Windows;

namespace DesktopManager.Cli;

internal partial class AutomationWindow {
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
                Pages.SelectedIndex = 0;
                await Perform(false);
                break;
            case "highlight":
                await Outline();
                break;
            case "show code":
                Pages.SelectedIndex = 1;
                Report("Showing a preview command.");
                break;
            case "show history":
                Pages.SelectedIndex = 4;
                Report("Showing local session history.");
                break;
        }
    }
}
