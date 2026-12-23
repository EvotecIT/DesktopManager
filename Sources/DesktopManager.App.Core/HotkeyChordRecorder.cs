using DesktopHotkeyModifiers = global::DesktopManager.HotkeyModifiers;
using DesktopVirtualKey = global::DesktopManager.VirtualKey;

namespace DesktopManager.App.Core;

/// <summary>
/// Turns raw key events into a hotkey gesture. The caller keeps swallowed keys away from other apps, so recording an
/// existing shortcut does not run it.
/// </summary>
public sealed class HotkeyChordRecorder {
    private readonly HashSet<DesktopVirtualKey> _held = new();
    // Windows already knows these keys are down, so it must see their releases too.
    private readonly HashSet<DesktopVirtualKey> _heldBefore;
    private DesktopHotkeyModifiers _modifiers;

    /// <summary>Creates a recorder.</summary>
    /// <param name="heldKeys">Keys that were already down when recording started.</param>
    public HotkeyChordRecorder(params DesktopVirtualKey[] heldKeys) {
        _heldBefore = new HashSet<DesktopVirtualKey>(heldKeys);
        _modifiers = HeldModifiers();
    }

    /// <summary>Gets the recorded gesture, or null while recording.</summary>
    public string? Gesture { get; private set; }

    /// <summary>Gets whether Escape ended the recording.</summary>
    public bool Cancelled { get; private set; }

    /// <summary>Gets a short prompt or problem to show while recording.</summary>
    public string Message { get; private set; } = "Press the shortcut you want.";

    /// <summary>Gets whether every swallowed key was released, so the keyboard hook can be removed.</summary>
    public bool IsFinished => (Cancelled || Gesture != null) && _held.Count == 0;

    /// <summary>Handles a pressed key.</summary>
    /// <param name="key">Virtual key.</param>
    /// <returns><c>true</c> when the key must not reach other apps.</returns>
    public bool KeyDown(DesktopVirtualKey key) {
        if (_heldBefore.Contains(key)) {
            return false;
        }
        if (!_held.Add(key) || Cancelled || Gesture != null) {
            return true;
        }

        DesktopHotkeyModifiers modifier = GetModifier(key);
        if (modifier != DesktopHotkeyModifiers.None) {
            _modifiers |= modifier;
            Message = HotkeyGestureParser.Format(_modifiers, null) + " + …";
            return true;
        }

        if (key == DesktopVirtualKey.VK_ESCAPE && _modifiers == DesktopHotkeyModifiers.None) {
            Cancelled = true;
            return true;
        }

        if (_modifiers == DesktopHotkeyModifiers.None) {
            Message = "Hold Ctrl, Alt, Shift or Win with the key.";
            return true;
        }

        string gesture = HotkeyGestureParser.Format(_modifiers, key);
        if (HotkeyGestureParser.TryParse(gesture, out _, out _, out _)) {
            Gesture = gesture;
        } else {
            Message = "That key cannot be used in a shortcut. Try another one.";
        }
        return true;
    }

    /// <summary>Handles a released key.</summary>
    /// <param name="key">Virtual key.</param>
    /// <returns><c>true</c> when the key must not reach other apps. A key pressed before recording is still released normally.</returns>
    public bool KeyUp(DesktopVirtualKey key) {
        bool swallow = !_heldBefore.Remove(key) && _held.Remove(key);
        _modifiers = HeldModifiers();
        return swallow;
    }

    // Ctrl stays active while either Ctrl key is down.
    private DesktopHotkeyModifiers HeldModifiers() => _held.Concat(_heldBefore)
        .Aggregate(DesktopHotkeyModifiers.None, (modifiers, key) => modifiers | GetModifier(key));

    private static DesktopHotkeyModifiers GetModifier(DesktopVirtualKey key) => key switch {
        DesktopVirtualKey.VK_CONTROL or DesktopVirtualKey.VK_LCONTROL or DesktopVirtualKey.VK_RCONTROL => DesktopHotkeyModifiers.Control,
        DesktopVirtualKey.VK_MENU or DesktopVirtualKey.VK_LMENU or DesktopVirtualKey.VK_RMENU => DesktopHotkeyModifiers.Alt,
        DesktopVirtualKey.VK_SHIFT or DesktopVirtualKey.VK_LSHIFT or DesktopVirtualKey.VK_RSHIFT => DesktopHotkeyModifiers.Shift,
        DesktopVirtualKey.VK_LWIN or DesktopVirtualKey.VK_RWIN => DesktopHotkeyModifiers.Win,
        _ => DesktopHotkeyModifiers.None
    };
}
