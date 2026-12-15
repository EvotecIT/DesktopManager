using System.Management.Automation;

namespace DesktopManager.PowerShell;

/// <summary>Check whether a window is ready for foreground interaction.</summary>
/// <para type="description">Reads the foreground and input state without activating a window or sending input. The report gives the first blocker and a recommendation. A later action checks again.</para>
/// <example>
///   <summary>Check the editor before a foreground action</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
/// Test-DesktopInteraction -WindowHandle $wnd.Handle</code>
///   <para>Inspect Ready, Reason and Recommendation. This check does not verify a click point or control.</para>
/// </example>
[Cmdlet(VerbsDiagnostic.Test, "DesktopInteraction")]
[OutputType(typeof(DesktopInteractionReadiness))]
public sealed class CmdletTestDesktopInteraction : PSCmdlet {
    /// <para type="description">Exact top-level window handle in decimal or hexadecimal.</para>
    [Parameter(Mandatory = true)]
    public string WindowHandle { get; set; } = string.Empty;

    /// <inheritdoc/>
    protected override void ProcessRecord() {
        WriteObject(new DesktopAutomationService().DiagnoseInteraction(DesktopHandleParser.Parse(WindowHandle)));
    }
}
