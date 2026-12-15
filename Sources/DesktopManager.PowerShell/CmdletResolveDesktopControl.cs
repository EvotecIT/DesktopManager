using System.Management.Automation;

namespace DesktopManager.PowerShell;

/// <summary>Resolve one exact control and inspect its state and direct actions.</summary>
/// <para type="description">Uses the same lookup as Invoke-DesktopControlAction. Reports unavailable for a missing or ambiguous control. The result omits the control text.</para>
/// <example>
///   <summary>Inspect the Save button in an editor</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
/// Resolve-DesktopControl -WindowHandle $wnd.Handle -AutomationId Save</code>
///   <para>Use the exact identifier exposed by the application. Inspect State to see the available direct actions.</para>
/// </example>
[Cmdlet(VerbsDiagnostic.Resolve, "DesktopControl")]
[OutputType(typeof(DesktopControlUpdate))]
public sealed class CmdletResolveDesktopControl : DesktopControlSelectorCommand {
    /// <inheritdoc/>
    protected override void ProcessRecord() {
        WriteObject(new DesktopAutomationService().ResolveControl(CreateSelector()));
    }
}
