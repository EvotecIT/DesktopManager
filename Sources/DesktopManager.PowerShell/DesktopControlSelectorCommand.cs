using System;
using System.Management.Automation;

namespace DesktopManager.PowerShell;

/// <summary>Identifies one window and an exact child control for read-only inspection.</summary>
public abstract class DesktopControlSelectorCommand : PSCmdlet {
    /// <para type="description">Exact top-level window handle in decimal or hexadecimal.</para>
    [Parameter(Mandatory = true)]
    public string WindowHandle { get; set; } = string.Empty;

    /// <para type="description">Native child control handle in decimal or hexadecimal.</para>
    [Parameter(Mandatory = true, ParameterSetName = "Handle")]
    public string Handle { get; set; }

    /// <para type="description">Exact, unique UI Automation identifier in this window.</para>
    [Parameter(Mandatory = true, ParameterSetName = "AutomationId")]
    public string AutomationId { get; set; }

    /// <summary>Builds the selector shared with verified actions.</summary>
    protected DesktopControlSelector CreateSelector() =>
        new DesktopControlSelector(DesktopHandleParser.Parse(WindowHandle),
            Handle == null ? IntPtr.Zero : DesktopHandleParser.Parse(Handle), AutomationId);
}
