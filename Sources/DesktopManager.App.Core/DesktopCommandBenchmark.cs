using System.Diagnostics;

namespace DesktopManager.App.Core;

/// <summary>One local planning run. No windows are inspected or moved by the benchmark.</summary>
public sealed record DesktopCommandBenchmark(double FirstMicroseconds, double MedianMicroseconds, double P95Microseconds,
    int Samples, int Correct, int WrongTargets, int UnexpectedAccepts) {
    private static readonly (string Input, LocalDesktopCommand? Expected)[] Cases = [
        ("move this window to monitor 3 top right", new(DesktopCommandKind.Place, 3, "Top Right")),
        ("Display five", new(DesktopCommandKind.Place, 5, "Center")),
        ("bottom left", new(DesktopCommandKind.Place, null, "Bottom Left")),
        ("  MONITOR  2   maximize", new(DesktopCommandKind.Place, 2, "Maximize")),
        ("remember my layout", new(DesktopCommandKind.Remember)),
        ("preview restore", new(DesktopCommandKind.Preview)),
        ("restore my displays", new(DesktopCommandKind.Restore)),
        ("identify displays", new(DesktopCommandKind.Identify)),
        ("undo last restore", new(DesktopCommandKind.Undo)),
        ("monitor 3 or 4", null),
        ("monitor 0", null),
        ("restore displays and pause hotkeys", null)
    ];

    /// <summary>Measures the first call of this run and then a warmed fixed corpus using nearest-rank percentiles.</summary>
    public static DesktopCommandBenchmark Run() {
        var clock = Stopwatch.StartNew();
        LocalDesktopCommand.Parse(Cases[0].Input);
        var first = clock.Elapsed.TotalMicroseconds;
        foreach (var item in Cases) { LocalDesktopCommand.Parse(item.Input); }
        var times = new double[Cases.Length * 100];
        int correct = 0, wrong = 0, accepted = 0;
        for (int i = 0; i < times.Length; i++) {
            var item = Cases[i % Cases.Length];
            clock.Restart();
            var actual = LocalDesktopCommand.Parse(item.Input);
            times[i] = clock.Elapsed.TotalMicroseconds;
            if (actual == item.Expected) {
                correct++;
            } else if (actual != null && item.Expected == null) {
                accepted++;
            } else if (actual?.Kind == DesktopCommandKind.Place) {
                wrong++;
            }
        }
        Array.Sort(times);
        return new(first, times[(times.Length - 1) / 2], times[(int)Math.Ceiling(times.Length * 0.95) - 1],
            times.Length, correct, wrong, accepted);
    }
}
