using System;

namespace DesktopManager;

/// <summary>Checks around the editor's last content read, which may block on the provider.</summary>
internal sealed class ControlWriteGuard {
    internal ControlWriteGuard(Action checkResult, Action checkForeground, DesktopInteractionLease? lease = null) {
        Lease = lease;
        CheckResult = checkResult;
        CheckForeground = checkForeground;
    }

    internal DesktopInteractionLease? Lease { get; }
    internal Action CheckResult { get; }
    internal Action CheckForeground { get; }
}
