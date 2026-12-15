#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopManager;

internal sealed record DisplayRecoveryStep(WindowLayoutMatch Match, bool Move, string Reason);

/// <summary>Decides which placements still belong to the same windows after a display transition.</summary>
internal static class DisplayRecoveryPlan {
    internal static bool SamePlacement(WindowPosition a, WindowPosition b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom &&
        a.State == b.State && a.RestoreToMaximized == b.RestoreToMaximized;

    internal static bool SameWindow(WindowPosition a, WindowPosition b) =>
        a.Handle != IntPtr.Zero && a.Handle == b.Handle && a.ProcessId == b.ProcessId &&
        a.ThreadId == b.ThreadId && a.ClassName == b.ClassName && a.ProcessName == b.ProcessName && a.Title == b.Title;

    internal static IReadOnlyList<DisplayRecoveryStep> Create(WindowLayout saved, IReadOnlyList<WindowPosition> live,
        DisplayArrangement current, DisplayArrangement? reduced, IReadOnlyList<WindowPosition>? displaced, bool automatic) {
        if (saved.DisplayLayoutKey != current.Key) {
            throw new InvalidOperationException("The saved display layout does not match the connected monitors.");
        }
        var plan = WindowManager.BuildLayoutPlan(saved, live);
        return plan.Windows.Select(Decide).ToArray();

        DisplayRecoveryStep Decide(WindowLayoutMatch match) {
            DisplayRecoveryStep Skip(string reason) => new(match, false, reason);
            if (match.Window is not { } target) {
                return Skip(match.Status.ToString());
            }
            var original = match.SavedWindow;
            if (SamePlacement(target, original)) {
                return Skip("Already correct");
            }
            if (match.Method == WindowLayoutMatchMethod.Application) {
                return Skip("Title changed");
            }
            if (original.Handle != IntPtr.Zero && !SameWindow(original, target)) {
                return Skip("Window replaced");
            }
            var baseline = displaced?.FirstOrDefault(w => SameWindow(w, target));
            if (baseline != null && !SamePlacement(baseline, target)) {
                return Skip("Changed during disconnect");
            }
            if (displaced != null && baseline == null) {
                return Skip("Uncertain identity during disconnect");
            }
            if (automatic) {
                if (original.State != target.State || !current.Reliable || reduced == null || !reduced.Reliable || baseline == null ||
                    !SameWindow(original, target) || !current.LostDisplay(original, reduced) ||
                    target.State == WindowState.Maximize || target.IsCloaked ||
                    !reduced.Displays.Any(d => d.Contains(target))) {
                    return Skip("Review manually");
                }
            }
            return new DisplayRecoveryStep(match, true, "Restore");
        }
    }
}
#endif
