using DesktopManager.App.Core;
using System.Diagnostics;

namespace DesktopManager.App;

internal static class CrossAppBenchmark {
    private sealed class Sample : IDisposable {
        internal readonly Process Child;
        internal readonly string Role;
        internal readonly nint Window, Editor;

        internal Sample(Guid desktop, string role, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            Role = role;
            var file = Path.Combine(AppContext.BaseDirectory, "DesktopManager.HotkeyHost", "DesktopManager.HotkeyHost.exe");
            Child = Process.Start(new ProcessStartInfo(file) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "--benchmark-window", desktop.ToString("N"), role }
            }) ?? throw new InvalidOperationException();
            try {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                // Bound startup even if a blocked pipe read ignores cancellation on Windows.
                var read = Child.StandardOutput.ReadLineAsync(limit.Token).AsTask();
                var line = read.WaitAsync(limit.Token).GetAwaiter().GetResult();
                limit.Token.ThrowIfCancellationRequested();
                if (line?.Split(' ') is not [var window, var edit] || !nint.TryParse(window, out Window) ||
                    !nint.TryParse(edit, out Editor) || Window == 0 || Editor == 0) {
                    throw new InvalidOperationException("The sample app did not create its editor.");
                }
            } catch {
                CloseSample(graceful: false);
                throw;
            }
        }

        // SetWindowPos may be waiting for this process to pump messages. Terminate only
        // this owned sample on the cancelling thread so the worker can finish unwinding.
        internal void Interrupt() {
            try {
                Child.Kill();
            } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
                // Already exiting or unavailable. Dispose still closes the pipe and waits for exit.
            }
        }

        public void Dispose() => CloseSample(graceful: true);

        private void CloseSample(bool graceful) {
            using (Child) {
                if (graceful) {
                    try {
                        Child.StandardInput.Close();
                        if (Child.WaitForExit(1000)) { return; }
                    } catch (IOException) {
                        // A broken pipe does not establish that the sample has exited.
                    }
                }
                Interrupt();
                if (!Child.WaitForExit(5000)) {
                    throw new BenchmarkCleanupException("A benchmark sample did not exit. Check Diagnostics before retrying.");
                }
            }
        }
    }

    internal static async Task<List<(string Name, CommandMeasurements Report)>> Run(IProgress<string> progress, CancellationToken token) {
        var results = new List<(string, CommandMeasurements)>();
        await BenchmarkDesktop.Run(desktop => {
            var windows = new WindowManager();
            using var source = new Sample(desktop, "Source", token);
            using var stopSource = token.Register(source.Interrupt);
            using var destination = new Sample(desktop, "Destination", token);
            using var stopDestination = token.Register(destination.Interrupt);

            // Discover by title and PID on every trial. The handshake handles are independent
            // ground truth, never selectors. Refuse ambiguous or mismatched controls before writing.
            (WindowInfo Window, WindowControlInfo Editor)? Resolve(Sample sample, ref bool wrongTarget) {
                token.ThrowIfCancellationRequested();
                if (sample.Child.HasExited) { throw new InvalidOperationException("A sample app closed."); }
                var matches = windows.GetWindows(name: sample.Role, processId: sample.Child.Id);
                if (matches.Count != 1) { return null; }
                if (matches[0].Handle != sample.Window || matches[0].ProcessId != sample.Child.Id) {
                    wrongTarget = true;
                    return null;
                }
                var controls = windows.GetControls(matches[0], new WindowControlQueryOptions { ClassNamePattern = "EDIT" });
                if (controls.Count != 1) { return null; }
                if (controls[0].Handle != sample.Editor || controls[0].ParentWindowHandle != sample.Window) {
                    wrongTarget = true;
                    return null;
                }
                return (matches[0], controls[0]);
            }

            CommandMeasurement Trial(bool move, int index) {
                var watch = Stopwatch.StartNew();
                double plan = 0;
                CommandMeasurement Score(bool correct, bool wrong = false) => new(plan, watch.Elapsed.TotalMilliseconds, correct, wrong);
                bool wrongTarget = false;
                var from = Resolve(source, ref wrongTarget);
                var to = Resolve(destination, ref wrongTarget);
                if (from == null || to == null) { return Score(false, wrongTarget); }
                var (window, editor) = to.Value;
                string text = $"{from.Value.Editor.Text} {index}";
                if (from.Value.Editor.Text != "Gdańsk" || editor.Text == text) { return Score(false); }
                bool left = index % 2 == 0;
                bool AtDestination(WindowInfo actual) => actual.Left == (left ? 0 : 400) && actual.Top == (left ? 0 : 300) &&
                    actual.Width == 400 && actual.Height == 300;
                if (move) {
                    if (AtDestination(window)) { return Score(false); }
                    var request = GridPlacement.Create(left ? "Top Left" : "Bottom Right", window, new MonitorPosition(0, 0, 800, 600), null);
                    request.GeometryTolerancePixels = 0;
                    plan = watch.Elapsed.TotalMilliseconds;
                    token.ThrowIfCancellationRequested();
                    var result = new WindowPlacementService().Apply(request);
                    if (result.ResolvedHandle != destination.Window || result.Window.Handle != destination.Window) { return Score(false, true); }
                    if (!result.Verified || !AtDestination(result.Window)) { return Score(false); }
                } else {
                    plan = watch.Elapsed.TotalMilliseconds;
                }
                token.ThrowIfCancellationRequested();
                windows.SetControlText(editor, text);
                var final = Resolve(destination, ref wrongTarget);
                var original = Resolve(source, ref wrongTarget);
                if (original != null && original.Value.Editor.Text != "Gdańsk") { return Score(false, true); }
                if (final == null || original == null) { return Score(false, wrongTarget); }
                return Score(final.Value.Editor.Text == text && (!move || AtDestination(final.Value.Window)));
            }

            foreach (bool move in new[] { false, true }) {
                string name = move ? "Place and transfer text" : "Transfer text";
                var trials = new List<CommandMeasurement>();
                for (int i = 0; i < LocalActionBenchmark.Trials; i++) {
                    trials.Add(Trial(move, i));
                }
                results.Add((name, CommandMeasurements.Summarize(trials)));
                progress.Report(name);
            }
        }, token);
        return results;
    }
}
