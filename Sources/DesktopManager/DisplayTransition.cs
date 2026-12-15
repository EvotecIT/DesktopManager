#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopManager;

/// <summary>One disconnect cycle. Retain its evidence after return for previews, retries and undo.</summary>
internal sealed class DisplayTransition(DisplayArrangement original, string? remaining, WindowLayout saved) {
    private uint? _lastBaselineInput;
    internal DisplayArrangement? Reduced { get; private set; }
    internal WindowPosition[]? Displaced { get; private set; }
    internal bool Returned { get; private set; }
    internal bool CanAutomate { get; private set; }

    internal bool NeedsBaseline(DisplayArrangement current) =>
        current.Displays.Count < original.Displays.Count &&
        (Returned || Reduced == null || current.Displays.Count < Reduced.Displays.Count) &&
        current.Displays.All(d => original.Displays.Any(o => o.Identity == d.Identity));

    internal void Record(DisplayArrangement current, WindowPosition[] windows, bool uninterrupted, uint input) {
        if (!NeedsBaseline(current)) { return; }
        if (Returned || Reduced == null) {
            CanAutomate = uninterrupted;
            Displaced = windows;
        } else {
            // An intermediate arrangement was stable. Don't treat edits there as new displacement.
            // Keep the first evidence for windows already displaced. Defer ambiguous multi-stage moves.
            bool continuous = uninterrupted && _lastBaselineInput == input;
            CanAutomate &= continuous && Reduced.Reliable;
            Displaced = Displaced!.Select(previous => {
                var next = windows.FirstOrDefault(w => DisplayRecoveryPlan.SameWindow(previous, w));
                bool previouslyUnchanged = saved.Windows.Any(w => DisplayRecoveryPlan.SameWindow(previous, w) &&
                    DisplayRecoveryPlan.SamePlacement(previous, w));
                return continuous && next != null && previouslyUnchanged && Reduced.LostDisplay(previous, current) ? next : previous;
            }).ToArray();
        }
        _lastBaselineInput = input;
        Reduced = current;
        Returned = false;
    }

    internal bool Return(DisplayArrangement current) {
        if (Reduced == null || Returned || current.Key != original.Key) { return false; }
        Returned = true;
        CanAutomate &= remaining == null || (Reduced.Displays.Count == 1 && Reduced.Displays[0].Identity == remaining);
        return true;
    }
}
#endif
