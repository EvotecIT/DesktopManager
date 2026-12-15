using DesktopManager.App.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DesktopManager.App;

internal static class InstalledAppBenchmark {
    private sealed record Endpoint(BenchmarkUtility Process, int Id, string Class, nint Window, nint Control);
    private sealed record Target(WindowInfo Window, WindowControlInfo Control);

    // Independent ground truth for the native product label and the "Characters to copy" field.
    [DllImport("user32.dll")]
    private static extern nint GetDlgItem(nint window, int id);

    private static Endpoint WaitForControl(WindowManager windows, BenchmarkUtility app, int id, string name, CancellationToken token) {
        var clock = Stopwatch.StartNew();
        do {
            token.ThrowIfCancellationRequested();
            if (app.Exited) { break; }
            var matches = windows.GetWindows(processId: app.Id).Where(w => GetDlgItem(w.Handle, id) != 0).ToArray();
            if (matches.Length == 1) {
                var window = matches[0];
                var controls = windows.GetControls(window, new WindowControlQueryOptions { Id = id });
                if (controls.Count == 1 && string.Equals(controls[0].ClassName, name, StringComparison.OrdinalIgnoreCase) &&
                    controls[0].Handle == GetDlgItem(window.Handle, id) && (name != "Static" || !string.IsNullOrWhiteSpace(controls[0].Text))) {
                    return new(app, id, name, window.Handle, controls[0].Handle);
                }
            }
            token.WaitHandle.WaitOne(40);
        } while (clock.Elapsed < TimeSpan.FromSeconds(8));
        throw new InvalidOperationException("The expected Windows utility or control was unavailable.");
    }

    private static Target? Resolve(WindowManager windows, Endpoint expected, ref bool wrong) {
        if (expected.Process.Exited) { throw new InvalidOperationException("A benchmark utility closed."); }
        var matches = windows.GetWindows(processId: expected.Process.Id).Where(w => GetDlgItem(w.Handle, expected.Id) != 0).ToArray();
        if (matches.Length != 1) { return null; }
        var window = matches[0];
        var controls = windows.GetControls(window, new WindowControlQueryOptions { Id = expected.Id });
        if (controls.Count != 1) { return null; }
        var control = controls[0];
        if (window.Handle != expected.Window || window.ProcessId != expected.Process.Id || control.Handle != expected.Control ||
            control.ParentWindowHandle != expected.Window || !string.Equals(control.ClassName, expected.Class, StringComparison.OrdinalIgnoreCase)) {
            wrong = true;
            return null;
        }
        return new(window, control);
    }

    internal static async Task<List<(string Name, CommandMeasurements Report)>> Run(IProgress<string> progress, CancellationToken token) {
        var results = new List<(string, CommandMeasurements)>();
        await BenchmarkDesktop.Run(desktop => {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var limit = timeout.Token;
            using var about = new BenchmarkUtility(desktop, false, limit);
            using var map = new BenchmarkUtility(desktop, true, limit);
            var windows = new WindowManager();
            var source = WaitForControl(windows, about, 13568, "Static", limit);
            var destination = WaitForControl(windows, map, 104, "RICHEDIT50W", limit);
            foreach (bool move in new[] { false, true }) {
                string name = move ? "Move and transfer" : "Transfer label";
                var trials = new List<CommandMeasurement>();
                for (int i = 0; i < LocalActionBenchmark.Trials; i++) {
                    limit.ThrowIfCancellationRequested();
                    trials.Add(Trial(windows, source, destination, move, i, limit));
                }
                results.Add((name, CommandMeasurements.Summarize(trials)));
                progress.Report(name);
            }
            limit.ThrowIfCancellationRequested();
        }, token);
        return results;
    }

    private static CommandMeasurement Trial(WindowManager windows, Endpoint source, Endpoint destination, bool move, int index, CancellationToken token) {
        var clock = Stopwatch.StartNew();
        bool wrong = false;
        var from = Resolve(windows, source, ref wrong);
        var to = Resolve(windows, destination, ref wrong);
        double plan = clock.Elapsed.TotalMilliseconds;
        CommandMeasurement Score(bool success) => new(plan, clock.Elapsed.TotalMilliseconds, success && !wrong, wrong);
        if (from == null || to == null || string.IsNullOrWhiteSpace(from.Control.Text)) { return Score(false); }
        string text = $"{from.Control.Text} {(move ? "B" : "A")}{index}";
        if (to.Control.Text == text) { return Score(false); }
        var window = to.Window;
        int offset = index % 2 == 0 ? 48 : 128;
        bool Placed(WindowInfo w) => w.Left == offset && w.Top == offset && w.Width == window.Width && w.Height == window.Height;
        if (move) {
            if (Placed(window)) { return Score(false); }
            var request = new WindowPlacementRequest {
                TargetWindowHandle = destination.Window, Placement = WindowPlacementKind.ExactRectangle,
                ExactLeft = offset, ExactTop = offset, ExactWidth = window.Width, ExactHeight = window.Height,
                GeometryTolerancePixels = 0, MaxAttempts = 1
            };
            plan = clock.Elapsed.TotalMilliseconds;
            token.ThrowIfCancellationRequested();
            var result = new WindowPlacementService().Apply(request);
            wrong = result.ResolvedHandle != destination.Window || result.Window.Handle != destination.Window;
            if (wrong || !result.Verified || !Placed(result.Window)) { return Score(false); }
            to = Resolve(windows, destination, ref wrong);
            if (to == null) { return Score(false); }
        } else {
            plan = clock.Elapsed.TotalMilliseconds;
        }
        token.ThrowIfCancellationRequested();
        windows.SetControlText(to.Control, text);
        var after = Resolve(windows, destination, ref wrong);
        var original = Resolve(windows, source, ref wrong);
        if (original != null && original.Control.Text != from.Control.Text) { wrong = true; }
        return Score(original != null && after != null && after.Control.Text == text && (!move || Placed(after.Window)));
    }
}
