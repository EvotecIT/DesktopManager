#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopManager;

/// <summary>One disconnect cycle. Retain its evidence after return for previews, retries and undo.</summary>
internal sealed class DisplayTransition(DisplayArrangement original, string? remaining, WindowLayout saved) {
    private uint? _lastBaselineInput;
    internal DisplayArrangement? Reduced { get; private set; }
    private WindowPosition[]? _firstDisplacement;
    private WindowPosition[]? _manualBaseline;
    internal bool Returned { get; private set; }
    internal bool CanAutomate { get; private set; }

    internal IReadOnlyList<DisplayRecoveryStep> Plan(DisplayArrangement current, IReadOnlyList<WindowPosition> live, bool automatic) =>
        DisplayRecoveryPlan.Create(saved, live, current, Reduced, automatic ? _firstDisplacement : _manualBaseline, automatic);

    internal bool NeedsBaseline(DisplayArrangement current) =>
        current.Displays.Count < original.Displays.Count &&
        (Returned || Reduced == null || current.Displays.Count < Reduced.Displays.Count) &&
        current.Displays.All(d => original.Displays.Any(o => o.Identity == d.Identity));

    internal void Record(DisplayArrangement current, WindowPosition[] windows, bool uninterrupted, uint input) {
        if (!NeedsBaseline(current)) { return; }
        if (Returned || Reduced == null) {
            CanAutomate = uninterrupted;
            _firstDisplacement = _manualBaseline = windows;
        } else {
            // An app can reposition a window without generating input. Only an explicit preview
            // may use later observations. Automatic recovery always compares with the first sample.
            bool continuous = uninterrupted && _lastBaselineInput == input;
            CanAutomate &= continuous && Reduced.Reliable;
            _manualBaseline = _manualBaseline!.Select(previous => {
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
