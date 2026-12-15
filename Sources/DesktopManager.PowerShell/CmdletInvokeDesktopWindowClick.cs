using System;
using System.Collections.Generic;
using System.Management.Automation;
using System.Linq;

namespace DesktopManager.PowerShell;

/// <summary>Clicks a point relative to a desktop window.</summary>
/// <para type="synopsis">Clicks a point relative to a matching desktop window.</para>
/// <example>
///   <code>Invoke-DesktopWindowClick -Name "*Notepad*" -X 200 -Y 200</code>
/// </example>
/// <example>
///   <summary>Preview a click against a recent window screenshot</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Notepad*" | Select-Object -First 1
/// $shot = Invoke-DesktopWindowScreenshot -Window $wnd -Observe
/// Invoke-DesktopWindowClick -Name $wnd.Title -ObservationId $shot.ObservationId -X 120 -Y 80 -Mode Preview</code>
///   <para>Check an outer-window screenshot point without sending input. Use Foreground only for an already active window.</para>
/// </example>
[Cmdlet(VerbsLifecycle.Invoke, "DesktopWindowClick", SupportsShouldProcess = true)]
public sealed class CmdletInvokeDesktopWindowClick : PSCmdlet {
    /// <summary>
    /// <para type="description">Title of the window to match. Supports wildcards.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = "ByName")]
    public string Name { get; set; } = "*";

    /// <summary>
    /// <para type="description">Use the current foreground window instead of matching by name.</para>
    /// </summary>
    [Parameter(Mandatory = true, ParameterSetName = "ActiveWindow")]
    public SwitchParameter ActiveWindow { get; set; }

    /// <summary>
    /// <para type="description">Horizontal coordinate relative to the window bounds.</para>
    /// </summary>
    [Parameter]
    public int? X { get; set; }

    /// <summary>
    /// <para type="description">Vertical coordinate relative to the window bounds.</para>
    /// </summary>
    [Parameter]
    public int? Y { get; set; }

    /// <summary>
    /// <para type="description">Horizontal coordinate ratio from 0 to 1 relative to the target bounds.</para>
    /// </summary>
    [Parameter]
    public double? XRatio { get; set; }

    /// <summary>
    /// <para type="description">Vertical coordinate ratio from 0 to 1 relative to the target bounds.</para>
    /// </summary>
    [Parameter]
    public double? YRatio { get; set; }

    /// <summary>
    /// <para type="description">Saved reusable target name to click instead of supplying coordinates directly.</para>
    /// </summary>
    [Parameter]
    public string TargetName { get; set; }

    /// <summary>
    /// <para type="description">Mouse button to use for the click.</para>
    /// </summary>
    [Parameter]
    public MouseButton Button { get; set; } = MouseButton.Left;

    /// <summary>
    /// <para type="description">Activate the window before clicking.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter Activate { get; set; }

    /// <summary>
    /// <para type="description">Interpret the supplied coordinates relative to the client area instead of the outer window bounds.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter ClientArea { get; set; }

    /// <summary>
    /// <para type="description">Re-query the target window after the click and report the observed postcondition.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter Verify { get; set; }

    /// <summary>
    /// <para type="description">Geometry verification tolerance in pixels.</para>
    /// </summary>
    [Parameter]
    public int VerificationTolerancePixels { get; set; } = 10;

    /// <summary>
    /// <para type="description">Return a structured mutation result object for the clicked window.</para>
    /// </summary>
    [Parameter]
    public SwitchParameter PassThru { get; set; }

    /// <para type="description">Require a current full-window screenshot from Invoke-DesktopWindowScreenshot -Observe. Use integer X and Y in screenshot pixels.</para>
    [Parameter]
    [ValidateNotNullOrEmpty]
    public string ObservationId { get; set; }

    /// <para type="description">Preview checks the point without input. Foreground permits a physical click. Background refuses physical input. Requires ObservationId.</para>
    [Parameter]
    public DesktopInteractionMode Mode { get; set; } = DesktopInteractionMode.Preview;

    /// <inheritdoc />
    protected override void BeginProcessing() {
        var automation = new DesktopAutomationService();
        var options = new WindowQueryOptions {
            TitlePattern = Name,
            ActiveWindow = ActiveWindow,
            IncludeHidden = true,
            IncludeCloaked = true,
            IncludeOwned = true,
            IncludeEmptyTitles = ActiveWindow ? true : null
        };

        if (MyInvocation.BoundParameters.ContainsKey(nameof(ObservationId)) || MyInvocation.BoundParameters.ContainsKey(nameof(Mode))) {
            if (string.IsNullOrWhiteSpace(ObservationId) || !X.HasValue || !Y.HasValue || XRatio.HasValue || YRatio.HasValue ||
                !string.IsNullOrEmpty(TargetName) || Activate || ClientArea || Verify) {
                throw new ArgumentException("Supply ObservationId and full-window X and Y without other targets, activation, client area or verification.");
            }
            if (Mode != DesktopInteractionMode.Foreground || ShouldProcess(ActiveWindow ? "active window" : Name, $"Click observed point {X},{Y}")) {
                WriteObject(CmdletInvokeDesktopWindowScreenshot.ClickSession.Click(options, ObservationId, X.Value, Y.Value, Mode, Button));
            }
            return;
        }

        string targetText = !string.IsNullOrWhiteSpace(TargetName)
            ? $"target '{TargetName}'"
            : X.HasValue && Y.HasValue
                ? $"{X},{Y}"
                : $"{XRatio},{YRatio}";
        if (ShouldProcess(ActiveWindow ? "active window" : Name, $"Click point {targetText}")) {
            WindowInfo requestedWindow = automation.GetWindows(options).FirstOrDefault();
            try {
                IReadOnlyList<WindowInfo> windows = !string.IsNullOrWhiteSpace(TargetName)
                    ? automation.ClickWindowTarget(options, TargetName, Button, Activate, all: false)
                    : automation.ClickWindowPoint(options, X, Y, XRatio, YRatio, Button, Activate, ClientArea, all: false);
                if (!Verify.IsPresent && !PassThru.IsPresent) {
                    WriteObject(windows, true);
                    return;
                }

                WriteMutationResult(automation, windows, requestedWindow);
            } catch (Exception ex) {
                if (!Verify.IsPresent && !PassThru.IsPresent) {
                    throw;
                }

                WriteWarning($"Failed to click window '{requestedWindow?.Title ?? Name}': {ex.Message}");
                if (requestedWindow != null) {
                    WriteObject(DesktopWindowMutationVerifier.CreateFailureRecord("click", requestedWindow, ex.Message, Verify.IsPresent, VerificationTolerancePixels));
                }
            }
        }
    }

    private void WriteMutationResult(DesktopAutomationService automation, IReadOnlyList<WindowInfo> windows, WindowInfo requestedWindow) {
        if (windows.Count == 0 && requestedWindow != null) {
            WriteObject(DesktopWindowMutationVerifier.Verify(
                automation,
                "click",
                requestedWindow,
                VerificationTolerancePixels,
                requireForeground: Activate.IsPresent));
            return;
        }

        foreach (WindowInfo window in windows) {
            WriteObject(DesktopWindowMutationVerifier.Verify(
                automation,
                "click",
                window,
                VerificationTolerancePixels,
                requireForeground: Activate.IsPresent));
        }
    }
}
