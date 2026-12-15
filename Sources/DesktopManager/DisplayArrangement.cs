#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DesktopManager;

internal sealed record DisplayAreaSnapshot(string Identity, bool Primary, MonitorPosition Bounds,
    MonitorPosition Work, uint? DpiX, uint? DpiY, DisplayOrientation? Orientation) {
    // The map number is for the current preview only. It is not a physical identity.
    internal int Number { get; init; }
    internal int Index { get; init; } = -1;

    internal bool Contains(WindowPosition window) =>
        (long)window.Left + window.Right >= 2L * Bounds.Left && (long)window.Left + window.Right < 2L * Bounds.Right &&
        (long)window.Top + window.Bottom >= 2L * Bounds.Top && (long)window.Top + window.Bottom < 2L * Bounds.Bottom;
}

// Only exact arrangements share a snapshot. Geometry is supporting evidence, never physical identity.
internal sealed class DisplayArrangement {
    internal string Key { get; }
    internal IReadOnlyList<DisplayAreaSnapshot> Displays { get; }
    internal bool Reliable { get; }

    internal DisplayArrangement(IEnumerable<DisplayAreaSnapshot> displays) {
        Displays = displays.OrderBy(d => d.Identity, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Bounds.Left).ThenBy(d => d.Bounds.Top).ToArray();
        if (Displays.Count == 0 || Displays.Count(d => d.Primary) != 1 ||
            Displays.Any(d => d.Bounds.Right <= d.Bounds.Left || d.Bounds.Bottom <= d.Bounds.Top)) {
            throw new InvalidOperationException("Waiting for a complete display configuration.");
        }
        Reliable = Displays.All(d => !string.IsNullOrWhiteSpace(d.Identity) &&
            !d.Identity.StartsWith("geometry:", StringComparison.OrdinalIgnoreCase) && d.Orientation.HasValue && d.DpiX > 0 && d.DpiY > 0) &&
            Displays.Select(d => d.Identity).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Displays.Count;
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true)) {
            foreach (var display in Displays) {
                writer.Write(display.Identity.ToUpperInvariant());
                writer.Write(display.Primary);
                writer.Write(display.DpiX ?? 0);
                writer.Write(display.DpiY ?? 0);
                writer.Write((int?)display.Orientation ?? -1);
                foreach (var rect in new[] { display.Bounds, display.Work }) {
                    writer.Write(rect.Left);
                    writer.Write(rect.Top);
                    writer.Write(rect.Right);
                    writer.Write(rect.Bottom);
                }
            }
        }
        Key = Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }

    internal static DisplayArrangement Read() => WindowDpiContext.Execute(() => {
        var monitors = new Monitors();
        var topology = monitors.GetMonitorTopology(refresh: true);
        var native = new MonitorSnapshotNative();
        return new DisplayArrangement(topology.Items.Select((item, index) => {
            var monitor = item.Monitor;
            bool dpi = native.TryGetDpi(monitor.Rect, out uint x, out uint y);
            DisplayOrientation? orientation = null;
            try {
                orientation = monitor.ReadSnapshotMode().Orientation;
            } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) {
                // Incomplete mode information only permits a confirmed manual restore.
            }
            return new DisplayAreaSnapshot(item.Identity.StableKey, monitor.IsPrimary, monitor.Position,
                monitor.WorkingArea, dpi ? x : null, dpi ? y : null, orientation) { Number = index + 1, Index = monitor.Index };
        }));
    });

    internal string PathIn(string root) => Path.Combine(root, "Displays", Key + ".json");

    internal bool LostDisplay(WindowPosition window, DisplayArrangement reduced) {
        var original = Displays.FirstOrDefault(d => d.Contains(window));
        return original != null && !reduced.Displays.Any(d =>
            string.Equals(original.Identity, d.Identity, StringComparison.OrdinalIgnoreCase));
    }
}
#endif
