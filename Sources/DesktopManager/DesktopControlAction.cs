using System;
using System.Linq;

namespace DesktopManager;

/// <summary>One action on a resolved control.</summary>
public enum DesktopControlAction {
    /// <summary>Invoke the control's primary action.</summary>
    Invoke = 1,
    /// <summary>Replace the control's text.</summary>
    SetText,
    /// <summary>Send a sequence of virtual keys.</summary>
    SendKeys
}

/// <summary>Requests one action and a specific observable postcondition in the same window.</summary>
public sealed class DesktopControlActionRequest {
    /// <summary>Action to dispatch once.</summary>
    public DesktopControlAction Action { get; set; }
    /// <summary>Interaction policy. The default is preview.</summary>
    public DesktopInteractionMode Mode { get; set; }
    /// <summary>Native handle of the top-level application window.</summary>
    public IntPtr WindowHandle { get; set; }
    /// <summary>Native child handle. Mutually exclusive with AutomationId.</summary>
    public IntPtr ControlHandle { get; set; }
    /// <summary>Exact UI Automation identifier for the action.</summary>
    public string? AutomationId { get; set; }
    /// <summary>Text for SetText, including an empty string to clear the field.</summary>
    public string? Text { get; set; }
    /// <summary>Virtual keys for SendKeys.</summary>
    public VirtualKey[]? Keys { get; set; }
    /// <summary>Optional native result control. Omit both result selectors to observe the action target.</summary>
    public IntPtr ResultHandle { get; set; }
    /// <summary>Optional exact UI Automation identifier of the result control.</summary>
    public string? ResultAutomationId { get; set; }
    /// <summary>Required complete text, compared literally and case sensitively.</summary>
    public string? ExpectedText { get; set; }
    /// <summary>Required check state, if specified.</summary>
    public bool? ExpectedChecked { get; set; }
    /// <summary>Required enabled state, if specified.</summary>
    public bool? ExpectedEnabled { get; set; }
    /// <summary>Post-dispatch observation budget in milliseconds, from 1 to 60000.</summary>
    public int TimeoutMilliseconds { get; set; } = 5000;

    internal DesktopControlActionRequest Snapshot() {
        var request = (DesktopControlActionRequest)MemberwiseClone();
        request.Keys = Keys?.ToArray();
        return request;
    }

    internal string? Validate() {
        if (WindowHandle == IntPtr.Zero || !ValidSelector(ControlHandle, AutomationId) ||
            ((ResultHandle != IntPtr.Zero || ResultAutomationId != null) && !ValidSelector(ResultHandle, ResultAutomationId))) {
            return "invalid-selector";
        }
        if (Mode is not (DesktopInteractionMode.Preview or DesktopInteractionMode.Background or DesktopInteractionMode.Foreground) ||
            TimeoutMilliseconds is < 1 or > 60000) {
            return "invalid-policy";
        }
        if (ExpectedText == null && !ExpectedChecked.HasValue && !ExpectedEnabled.HasValue) {
            return "missing-expectation";
        }
        if (ExpectedText?.Length > 4096 || ExpectedText?.Contains('\0') == true) {
            return "invalid-expectation";
        }
        bool valid = Action switch {
            DesktopControlAction.Invoke => Text == null && Keys == null,
            DesktopControlAction.SetText => Text != null && Text.Length <= DesktopTextObservationOptions.MaximumTextLength && !Text.Contains('\0') && Keys == null,
            DesktopControlAction.SendKeys => Text == null && Keys is { Length: > 0 and <= 64 } &&
                Keys.All(key => Enum.IsDefined(typeof(VirtualKey), key)),
            _ => false
        };
        return valid ? null : "invalid-action";
    }

    private static bool ValidSelector(IntPtr handle, string? id) =>
        id == null ? handle != IntPtr.Zero : handle == IntPtr.Zero && !string.IsNullOrWhiteSpace(id) &&
            id.IndexOfAny(new[] { '*', '?', '\0' }) < 0;

    internal bool CanVerify(DesktopControlObservation state) =>
        (state.Source == "uia" || state.Source == "win32") &&
        (ExpectedText == null || (state.IsPassword == false && state.Capabilities.CanReadText && state.Text.IsComplete)) &&
        (!ExpectedChecked.HasValue || state.IsChecked.HasValue) && (!ExpectedEnabled.HasValue || state.IsEnabled.HasValue);

    internal bool Matches(DesktopControlObservation state) =>
        CanVerify(state) && (ExpectedText == null || state.Text.Value == ExpectedText) &&
        (!ExpectedChecked.HasValue || ExpectedChecked == state.IsChecked) &&
        (!ExpectedEnabled.HasValue || ExpectedEnabled == state.IsEnabled);
}
