using System.Management.Automation;
using System.Runtime.Versioning;

namespace DesktopManager.PowerShell;

/// <summary>Takes a screenshot of a window or control.</summary>
/// <para type="description">Returns a DesktopFrame by default or the PNG path when supplied. With Observe, returns a WindowClickObservation instead.</para>
/// <para type="synopsis">Captures a screenshot of a window or control.</para>
/// <example>
///   <code>$wnd = Get-DesktopWindow -Name "*Notepad*" | Select-Object -First 1
/// Invoke-DesktopWindowScreenshot -Window $wnd -Path "window.png"</code>
/// </example>
/// <example>
///   <summary>Save a window screenshot and keep its observation</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Notepad*" | Select-Object -First 1
/// $shot = Invoke-DesktopWindowScreenshot -Window $wnd -Path "review.png" -Observe</code>
///   <para>Record a short-lived observation of the specified window and save its image for inspection.</para>
/// </example>
[Cmdlet(VerbsLifecycle.Invoke, "DesktopWindowScreenshot")]
[SupportedOSPlatform("windows")]
public sealed class CmdletInvokeDesktopWindowScreenshot : PSCmdlet {
    /// <summary>
    /// <para type="description">Window to capture.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = "Window")]
    public WindowInfo Window { get; set; } = null!;

    /// <summary>
    /// <para type="description">Control to capture.</para>
    /// </summary>
    [Parameter(Mandatory = true, Position = 0, ParameterSetName = "Control")]
    public WindowControlInfo Control { get; set; } = null!;

    /// <summary>
    /// <para type="description">Optional path to save the PNG image.</para>
    /// </summary>
    [Parameter(Mandatory = false, Position = 1)]
    public string Path { get; set; }

    internal static readonly DesktopClickSession ClickSession = new();

    /// <para type="description">Return a full window observation valid for guarded clicks in this process for 30 seconds. Optionally save the PNG with Path.</para>
    [Parameter(ParameterSetName = "Window")]
    public SwitchParameter Observe { get; set; }

    /// <inheritdoc/>
    protected override void BeginProcessing() {
        if (Observe) {
            var observation = ClickSession.CaptureObservation(new WindowQueryOptions {
                Handle = Window.Handle, IncludeEmptyTitles = true, IncludeOwned = true
            });
            if (MyInvocation.BoundParameters.ContainsKey(nameof(Path))) {
                observation.SavePng(Path);
            }
            ClickSession.Remember(observation.Baseline);
            WriteObject(observation);
            return;
        }
        var automation = new DesktopAutomationService();
        DesktopCapture capture = ParameterSetName == "Window"
            ? automation.CaptureWindow(Window.Handle)
            : automation.CaptureControl(Control);

        if (MyInvocation.BoundParameters.ContainsKey(nameof(Path))) {
            capture.Frame.SavePng(Path);
            WriteObject(Path);
        } else {
            WriteObject(capture.Frame);
        }
    }
}
