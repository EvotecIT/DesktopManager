using DesktopManager.App.Core;
using System.Diagnostics;

namespace DesktopManager.App;

internal static class LocalActionBenchmark {
    internal const int Trials = 13;

    internal static async Task<List<(string Name, CommandMeasurements Report)>> Run(IProgress<string> progress, CancellationToken token) {
        var results = new List<(string, CommandMeasurements)>();
        await BenchmarkDesktop.Run((window, edit) => {
            var windows = new WindowManager();
            var filter = new WindowControlQueryOptions { Handle = edit };
            WindowInfo ReadWindow() => windows.GetWindow(window) ?? throw new InvalidOperationException();
            WindowControlInfo ReadEditor() => windows.GetControls(ReadWindow(), filter).Single();

            void Series(string name, Func<bool, CommandMeasurement> measure) {
                var samples = new List<CommandMeasurement>();
                for (int i = 0; i < Trials; i++) {
                    token.ThrowIfCancellationRequested();
                    samples.Add(measure(i % 2 == 0));
                }
                results.Add((name, CommandMeasurements.Summarize(samples)));
                progress.Report(name);
            }

            CommandMeasurement Move(bool left, bool parse) {
                var watch = Stopwatch.StartNew();
                string expected = left ? "Top Left" : "Bottom Right";
                var command = parse ? LocalDesktopCommand.Parse(left ? "move this window to top left" : "bottom right")
                    : new LocalDesktopCommand(DesktopCommandKind.Place, null, expected);
                if (command != new LocalDesktopCommand(DesktopCommandKind.Place, null, expected)) {
                    return new(watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, false, command != null);
                }
                bool AtDestination(WindowInfo info) => info.Left == (left ? 0 : 400) && info.Top == (left ? 0 : 300) &&
                    info.Width == 400 && info.Height == 300;
                var before = ReadWindow();
                if (before.Handle != window || AtDestination(before)) {
                    return new(watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, false, before.Handle != window);
                }
                var request = GridPlacement.Create(command.Position!, before, new MonitorPosition(0, 0, 800, 600), null);
                request.GeometryTolerancePixels = 0;
                var planned = watch.Elapsed.TotalMilliseconds;
                var result = new WindowPlacementService().Apply(request);
                var actual = result.Window;
                bool wrong = result.ResolvedHandle != window || actual.Handle != window;
                bool correct = result.Verified && !wrong && AtDestination(actual);
                return new(planned, watch.Elapsed.TotalMilliseconds, correct, wrong);
            }

            CommandMeasurement Edit(bool first) {
                var watch = Stopwatch.StartNew();
                string text = first ? "Gdańsk" : "London";
                var target = ReadEditor();
                bool wrongTarget = target.Handle != edit || target.ParentWindowHandle != window;
                if (wrongTarget || target.Text == text) {
                    return new(watch.Elapsed.TotalMilliseconds, watch.Elapsed.TotalMilliseconds, false, wrongTarget);
                }
                var planned = watch.Elapsed.TotalMilliseconds;
                windows.SetControlText(target, text);
                var observed = ReadEditor();
                bool wrong = observed.Handle != edit || observed.ParentWindowHandle != window;
                return new(planned, watch.Elapsed.TotalMilliseconds, !wrong && observed.Text == text, wrong);
            }

            // An odd length lets each following series start at the opposite corner and with a different value.
            Series("Direct placement", first => Move(first, false));
            Series("Typed placement", first => Move(!first, true));
            Series("Edit and read back", Edit);
            Series("Place then edit", first => {
                var watch = Stopwatch.StartNew();
                var move = Move(first, true);
                if (!move.Correct) { return move; }
                token.ThrowIfCancellationRequested();
                var editResult = Edit(!first);
                return new(move.Plan + editResult.Plan, watch.Elapsed.TotalMilliseconds, editResult.Correct, editResult.WrongTarget);
            });
        }, token);
        return results;
    }
}
