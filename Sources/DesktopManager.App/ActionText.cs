using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DesktopManager.App.Core;

namespace DesktopManager.App;

/// <summary>Describes saved actions in the words the app uses everywhere.</summary>
internal static class ActionText {
    internal static string Words(string value) => Regex.Replace(value, "(?<=[a-z])(?=[A-Z])", " ");

    internal static string Placement(string? placement) => placement?.ToLowerInvariant() switch {
        "maximize" => "Maximize",
        "restore" => "Restore size",
        "lefthalf" => "Left half",
        "righthalf" => "Right half",
        "tophalf" => "Top half",
        "bottomhalf" => "Bottom half",
        "topleft" => "Top left quarter",
        "topright" => "Top right quarter",
        "bottomleft" => "Bottom left quarter",
        "bottomright" => "Bottom right quarter",
        "center" => "Center",
        null => "No position",
        _ => Words(placement!)
    };

    internal static string Describe(WindowHotkeyActionDefinition? action, IReadOnlyList<DisplayTile> displays) {
        if (action == null) {
            return "No action";
        }
        string placement = Placement(action.Placement);
        if (string.Equals(action.Placement, WindowPlacements.Restore, StringComparison.OrdinalIgnoreCase)) {
            return placement;
        }
        if (string.Equals(action.Placement, WindowPlacements.ExactRectangle, StringComparison.OrdinalIgnoreCase)) {
            return $"Fixed position {action.ExactLeft}, {action.ExactTop} · {action.ExactWidth} × {action.ExactHeight}";
        }
        string destination;
        if (!string.IsNullOrWhiteSpace(action.MonitorStableKey) || action.MonitorIndex != null) {
            var tile = displays.FirstOrDefault(display => string.IsNullOrWhiteSpace(action.MonitorStableKey)
                ? display.Item.Monitor.Index == action.MonitorIndex
                : string.Equals(display.Item.Identity.StableKey, action.MonitorStableKey, StringComparison.OrdinalIgnoreCase));
            destination = tile == null ? "the current display (saved display not connected)" : $"display {tile.Number} ({tile.Label})";
        } else {
            destination = (action.Monitor ?? "").ToLowerInvariant() switch {
                "current" => "the current display",
                "next" => "the next display",
                "previous" => "the previous display",
                "" => "an unknown display",
                _ => $"the {Words(action.Monitor!).ToLowerInvariant()} display"
            };
        }
        return $"{placement} on {destination}";
    }

    /// <summary>Shows a stored gesture with the names printed on the keyboard.</summary>
    internal static string Hotkey(string? gesture) {
        if (string.IsNullOrWhiteSpace(gesture)) {
            return "Not set";
        }
        if (!HotkeyGestureParser.TryParse(gesture, out var modifiers, out var key, out _)) {
            return gesture;
        }
        string name = key switch {
            VirtualKey.VK_PRIOR => "Page Up",
            VirtualKey.VK_NEXT => "Page Down",
            VirtualKey.VK_RETURN => "Enter",
            VirtualKey.VK_BACK => "Backspace",
            VirtualKey.VK_CAPITAL => "Caps Lock",
            _ when key.ToString().StartsWith("VK_OEM", StringComparison.Ordinal) && MapVirtualKey((uint)key, 2) is var code and > 32 and < 0x8000 =>
                ((char)code).ToString(),
            _ => HotkeyGestureParser.Format(HotkeyModifiers.None, key)
        };
        string held = HotkeyGestureParser.Format(modifiers, null);
        return string.Join(" + ", held.Split('+', StringSplitOptions.RemoveEmptyEntries).Append(name));
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapping);
}
