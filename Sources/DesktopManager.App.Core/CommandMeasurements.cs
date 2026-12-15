namespace DesktopManager.App.Core;

/// <summary>Milliseconds from the start of one trial. Planning is included in total time.</summary>
public sealed record CommandMeasurement(double Plan, double Total, bool Correct, bool WrongTarget = false, bool UnexpectedAccept = false) {
    /// <summary>Scores a completed suggestion. A null answer means an explicit refusal, never a transport failure.</summary>
    public static CommandMeasurement Suggestion(LocalDesktopCommand? expected, LocalDesktopCommand? reply, double milliseconds) =>
        new(milliseconds, milliseconds, expected == reply,
            expected != null && reply != null && expected != reply, expected == null && reply != null);
}

/// <summary>First attempt and nearest-rank latencies for subsequent correct trials only.</summary>
public sealed record CommandMeasurements(int Samples, int Correct, int WrongTargets, int UnexpectedAccepts,
    CommandMeasurement First, int WarmSamples, double? MedianPlan, double? MedianTotal, double? P95Total) {

    /// <summary>Keeps failed attempts in the accuracy denominator and out of successful completion times.</summary>
    public static CommandMeasurements Summarize(IReadOnlyList<CommandMeasurement> trials) {
        ArgumentNullException.ThrowIfNull(trials);
        if (trials.Count == 0) { throw new ArgumentException("At least one trial is required.", nameof(trials)); }
        var warm = trials.Skip(1).Where(t => t.Correct).ToArray();
        double? Rank(Func<CommandMeasurement, double> selector, double quantile) {
            if (warm.Length == 0) { return null; }
            return warm.Select(selector).Order().ElementAt((int)Math.Ceiling(warm.Length * quantile) - 1);
        }
        return new(trials.Count, trials.Count(t => t.Correct), trials.Count(t => t.WrongTarget),
            trials.Count(t => t.UnexpectedAccept), trials[0], warm.Length, Rank(t => t.Plan, .5),
            Rank(t => t.Total, .5), Rank(t => t.Total, .95));
    }
}
