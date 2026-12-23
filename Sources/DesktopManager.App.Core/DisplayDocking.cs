namespace DesktopManager.App.Core;

/// <summary>
/// Finds positions that Windows accepts for a dragged display: next to another one, without gaps or overlaps.
/// </summary>
public static class DisplayDocking {
    /// <summary>Moves a dropped display to the closest free edge.</summary>
    /// <param name="others">The displays that stay where they are.</param>
    /// <param name="dropped">Where the display was dropped.</param>
    /// <param name="snap">How close two edges must be to line up, in pixels.</param>
    /// <returns>The position, or null when every choice would separate some displays.</returns>
    public static MonitorPosition? Attach(IReadOnlyList<MonitorPosition> others, MonitorPosition dropped, int snap) {
        int width = dropped.Right - dropped.Left, height = dropped.Bottom - dropped.Top;
        MonitorPosition? best = null;
        double bestDistance = double.MaxValue;

        void Consider(int left, int top) {
            double x = (double)left - dropped.Left, y = (double)top - dropped.Top;
            double distance = x * x + y * y;
            var candidate = new MonitorPosition(left, top, left + width, top + height);
            if (distance < bestDistance && !others.Any(other => Overlaps(other, candidate)) && AllTouch(others.Append(candidate).ToArray())) {
                best = candidate;
                bestDistance = distance;
            }
        }

        foreach (MonitorPosition other in others) {
            foreach (int top in Along(dropped.Top, height, other.Top, other.Bottom, others.SelectMany(o => new[] { o.Top, o.Bottom }), snap)) {
                Consider(other.Left - width, top);
                Consider(other.Right, top);
            }
            foreach (int left in Along(dropped.Left, width, other.Left, other.Right, others.SelectMany(o => new[] { o.Left, o.Right }), snap)) {
                Consider(left, other.Top - height);
                Consider(left, other.Bottom);
            }
        }
        return best;
    }

    /// <summary>Checks that the displays form one group. Displays that only share a corner count, as they do in Windows.</summary>
    /// <param name="displays">The display positions.</param>
    /// <returns><c>true</c> when no display stands alone.</returns>
    public static bool AllTouch(IReadOnlyList<MonitorPosition> displays) {
        if (displays.Count == 0) {
            return true;
        }
        var reached = new HashSet<int> { 0 };
        var pending = new Queue<int>(reached);
        while (pending.Count > 0) {
            MonitorPosition current = displays[pending.Dequeue()];
            for (int i = 0; i < displays.Count; i++) {
                MonitorPosition other = displays[i];
                if (other.Left <= current.Right && other.Right >= current.Left && other.Top <= current.Bottom && other.Bottom >= current.Top && reached.Add(i)) {
                    pending.Enqueue(i);
                }
            }
        }
        return reached.Count == displays.Count;
    }

    /// <summary>Checks whether two displays cover the same pixels.</summary>
    /// <param name="first">One display.</param>
    /// <param name="second">The other display.</param>
    /// <returns><c>true</c> when they overlap.</returns>
    public static bool Overlaps(MonitorPosition first, MonitorPosition second) =>
        first.Left < second.Right && first.Right > second.Left && first.Top < second.Bottom && first.Bottom > second.Top;

    /// <summary>
    /// Offsets along a shared edge. Edges that nearly line up are aligned, otherwise the dropped offset is kept.
    /// The edges further away are included, because the dropped offset can be taken by another display.
    /// Part of the edge is always shared, so the pointer can cross it.
    /// </summary>
    private static IEnumerable<int> Along(int dropped, int length, int start, int end, IEnumerable<int> edges, int snap) {
        int shared = Math.Min(length, end - start) / 10;
        int min = start - length + shared, max = end - shared;
        int[] offsets = edges.SelectMany(edge => new[] { edge, edge - length })
            .Where(offset => offset >= min && offset <= max).Distinct().ToArray();
        return offsets.Any(offset => Math.Abs((long)offset - dropped) < snap) ? offsets : offsets.Append(Math.Min(Math.Max(dropped, min), max));
    }
}
