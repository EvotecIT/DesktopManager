using System;
using System.Collections.Generic;

namespace DesktopManager;

/// <summary>Live control identity, supported direct actions and state without control content.</summary>
public sealed class DesktopControlSnapshot {
    internal DesktopControlSnapshot(DesktopControlObservation observation, WindowControlInfo control) {
        ProcessId = observation.Identity.ProcessId;
        WindowHandle = observation.Identity.WindowHandleHex;
        Handle = control.Handle == IntPtr.Zero ? null : observation.Identity.ControlHandleHex;
        AutomationId = string.IsNullOrEmpty(control.AutomationId) ? null : control.AutomationId;
        Source = observation.Source;
        if (control.Handle == IntPtr.Zero) {
            Left = observation.Identity.Left;
            Top = observation.Identity.Top;
            Width = observation.Identity.Width;
            Height = observation.Identity.Height;
        } else {
            var bounds = WindowDpiContext.Execute(() =>
                MonitorNativeMethods.GetWindowRect(control.Handle, out RECT rect) ? rect : default);
            Left = bounds.Left;
            Top = bounds.Top;
            Width = Math.Max(0, bounds.Right - bounds.Left);
            Height = Math.Max(0, bounds.Bottom - bounds.Top);
        }
        ObservedAtUtc = observation.ObservedAtUtc;
        IsEnabled = observation.IsEnabled;
        IsVisible = observation.IsVisible;
        IsChecked = observation.IsChecked;
        IsFocused = observation.IsFocused;
        IsReadOnly = observation.IsReadOnly;
        CanCompareText = observation.IsPassword == false && observation.Capabilities.CanReadText &&
            observation.Text.IsComplete && !string.IsNullOrEmpty(observation.Text.ContentFingerprint);
        SupportsInvoke = observation.Capabilities.SupportsBackgroundClick;
        SupportsSetText = observation.IsPassword == false && observation.Capabilities.CanSetValue &&
            observation.Capabilities.SupportsBackgroundText;
        SupportsSendKeys = observation.IsPassword == false && observation.Capabilities.SupportsBackgroundKeys;
    }

    /// <summary>Left screen coordinate of the control.</summary>
    public int Left { get; }
    /// <summary>Top screen coordinate of the control.</summary>
    public int Top { get; }
    /// <summary>Width, or zero when unavailable.</summary>
    public int Width { get; }
    /// <summary>Height, or zero when unavailable.</summary>
    public int Height { get; }
    /// <summary>Owner process ID.</summary>
    public uint ProcessId { get; }
    /// <summary>Window handle in hexadecimal.</summary>
    public string WindowHandle { get; }
    /// <summary>Native child handle when available, in hexadecimal.</summary>
    public string? Handle { get; }
    /// <summary>Automation ID when selected by ID.</summary>
    public string? AutomationId { get; }
    /// <summary>Provider that read the live state.</summary>
    public string Source { get; }
    /// <summary>UTC time of this sample.</summary>
    public DateTime ObservedAtUtc { get; }
    /// <summary>Whether the control is enabled, if reported.</summary>
    public bool? IsEnabled { get; }
    /// <summary>Whether the control is visible, if reported.</summary>
    public bool? IsVisible { get; }
    /// <summary>Whether the control is checked, if reported.</summary>
    public bool? IsChecked { get; }
    /// <summary>Whether the control has focus, if reported.</summary>
    public bool? IsFocused { get; }
    /// <summary>Whether the control is read-only, if reported.</summary>
    public bool? IsReadOnly { get; }
    /// <summary>True when a complete, unrestricted text sample is available for comparison.</summary>
    public bool CanCompareText { get; }
    /// <summary>Whether the provider supports direct invocation.</summary>
    public bool SupportsInvoke { get; }
    /// <summary>Whether the provider supports direct text replacement.</summary>
    public bool SupportsSetText { get; }
    /// <summary>Whether the provider supports direct key delivery.</summary>
    public bool SupportsSendKeys { get; }

    internal IReadOnlyList<string> ChangesSince(DesktopControlSnapshot previous, bool textChanged) {
        var fields = new List<string>();
        void Compare(bool? current, bool? prior, string name) {
            if (current != prior) {
                fields.Add(name);
            }
        }
        if (Left != previous.Left || Top != previous.Top || Width != previous.Width || Height != previous.Height) {
            fields.Add("Bounds");
        }
        Compare(IsEnabled, previous.IsEnabled, nameof(IsEnabled));
        Compare(IsVisible, previous.IsVisible, nameof(IsVisible));
        Compare(IsChecked, previous.IsChecked, nameof(IsChecked));
        Compare(IsFocused, previous.IsFocused, nameof(IsFocused));
        Compare(IsReadOnly, previous.IsReadOnly, nameof(IsReadOnly));
        Compare(SupportsInvoke, previous.SupportsInvoke, nameof(SupportsInvoke));
        Compare(SupportsSetText, previous.SupportsSetText, nameof(SupportsSetText));
        Compare(SupportsSendKeys, previous.SupportsSendKeys, nameof(SupportsSendKeys));
        Compare(CanCompareText, previous.CanCompareText, nameof(CanCompareText));
        if (CanCompareText && previous.CanCompareText && textChanged) {
            fields.Add("Text");
        }
        return fields;
    }
}
