using DesktopManager.App.Core;
using System.Diagnostics;

namespace DesktopManager.App;

internal static class AssistantBenchmark {
    // Every prompt must miss the local grammar. No user text or desktop state is included.
    internal static readonly (string Prompt, LocalDesktopCommand? Expected)[] Examples = [
        ("Put this window in the upper right corner of screen 3.", new(DesktopCommandKind.Place, 3, "Top Right")),
        ("Umieść bieżące okno w lewym dolnym rogu monitora 2.", new(DesktopCommandKind.Place, 2, "Bottom Left")),
        ("Show me a preview of my saved window layout.", new(DesktopCommandKind.Preview)),
        ("Sprawdź pasek zadań.", new(DesktopCommandKind.CheckTaskbar)),
        ("Center this window and then identify all monitors.", null),
        ("Zapisz nowy układ okien.", null)
    ];

    internal static async Task<CommandMeasurements> Run(DesktopCommandAssistant host, IProgress<int> progress, CancellationToken token) {
        var samples = new List<CommandMeasurement>();
        foreach (var (prompt, expected) in Examples) {
            token.ThrowIfCancellationRequested();
            progress.Report(samples.Count + 1);
            var timer = Stopwatch.StartNew();
            try {
                var suggestion = await host.Suggest(prompt, token);
                samples.Add(CommandMeasurement.Suggestion(expected, suggestion, timer.Elapsed.TotalMilliseconds));
            } catch (InvalidDataException) {
                // An unsupported reply is a miss even for a prompt that calls for an explicit refusal.
                double elapsed = timer.Elapsed.TotalMilliseconds;
                samples.Add(new(elapsed, elapsed, false));
            }
        }
        return CommandMeasurements.Summarize(samples);
    }
}
