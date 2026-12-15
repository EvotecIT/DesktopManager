using System;
using System.Management.Automation;

namespace DesktopManager.PowerShell;

/// <summary>Preview or perform one control action and verify the resulting state.</summary>
/// <para type="description">Select one control by handle or exact AutomationId. Supply at least one expectation. All expectations must match after dispatch, and a pre-existing match prevents dispatch. The default mode is Preview.</para>
/// <example>
///   <summary>Preview a save and check a separate status control</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
/// Invoke-DesktopControlAction -WindowHandle $wnd.Handle -AutomationId Save -Action Invoke -ResultAutomationId Status -ExpectedText Saved -Mode Preview</code>
///   <para>Use the exact automation IDs from your application. Preview resolves the controls and reads the initial state without sending input.</para>
/// </example>
[Cmdlet(VerbsLifecycle.Invoke, "DesktopControlAction", SupportsShouldProcess = true)]
[OutputType(typeof(DesktopControlActionResult))]
public sealed class CmdletInvokeDesktopControlAction : PSCmdlet {
    /// <para type="description">Exact top-level window handle in decimal or hexadecimal.</para>
    [Parameter(Mandatory = true)]
    public string WindowHandle { get; set; } = string.Empty;

    /// <para type="description">Native child control handle in decimal or hexadecimal.</para>
    [Parameter(Mandatory = true, ParameterSetName = "Handle")]
    public string Handle { get; set; }

    /// <para type="description">Unique, exact UI Automation ID in the selected window.</para>
    [Parameter(Mandatory = true, ParameterSetName = "AutomationId")]
    public string AutomationId { get; set; }

    /// <para type="description">Choose Invoke, SetText or SendKeys.</para>
    [Parameter(Mandatory = true)]
    public DesktopControlAction Action { get; set; }

    /// <para type="description">Preview sends no input. Background uses direct control actions. Foreground also requires the window to be active and idle. Neither mode simulates typing.</para>
    [Parameter]
    public DesktopInteractionMode Mode { get; set; }

    /// <para type="description">Replacement text for SetText. Supply an empty string to clear the field.</para>
    [Parameter]
    [AllowEmptyString]
    public string Text { get; set; }

    /// <para type="description">Virtual keys for SendKeys.</para>
    [Parameter]
    public VirtualKey[] Keys { get; set; }

    /// <para type="description">Observe this child handle instead of the action target.</para>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string ResultHandle { get; set; }

    /// <para type="description">Observe this exact automation ID instead of the action target.</para>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string ResultAutomationId { get; set; }

    /// <para type="description">Complete, case-sensitive text to verify.</para>
    [Parameter]
    [AllowEmptyString]
    public string ExpectedText { get; set; }

    /// <para type="description">Check state to verify.</para>
    [Parameter]
    public bool? ExpectedChecked { get; set; }

    /// <para type="description">Enabled state to verify.</para>
    [Parameter]
    public bool? ExpectedEnabled { get; set; }

    /// <para type="description">Time allowed to verify the result after dispatch, in milliseconds.</para>
    [Parameter]
    [ValidateRange(1, 60000)]
    public int TimeoutMilliseconds { get; set; } = 5000;

    /// <inheritdoc/>
    protected override void ProcessRecord() {
        var request = new DesktopControlActionRequest {
            WindowHandle = DesktopHandleParser.Parse(WindowHandle),
            ControlHandle = Handle == null ? IntPtr.Zero : DesktopHandleParser.Parse(Handle),
            AutomationId = AutomationId,
            ResultHandle = ResultHandle == null ? IntPtr.Zero : DesktopHandleParser.Parse(ResultHandle),
            ResultAutomationId = ResultAutomationId,
            Action = Action, Mode = Mode, Text = Text, Keys = Keys,
            ExpectedText = ExpectedText, ExpectedChecked = ExpectedChecked, ExpectedEnabled = ExpectedEnabled,
            TimeoutMilliseconds = TimeoutMilliseconds
        };
        if (ResultHandle != null && request.ResultHandle == IntPtr.Zero) {
            throw new PSArgumentException("The result handle must be nonzero.");
        }
        if (Mode == DesktopInteractionMode.Preview || ShouldProcess($"Window {WindowHandle}, control {Handle ?? AutomationId}", Action.ToString())) {
            WriteObject(new DesktopAutomationService().PerformControlAction(request));
        }
    }
}
