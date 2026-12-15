using System;

namespace DesktopManager;

/// <summary>Checks around the editor's last content read, which may block on the provider.</summary>
internal sealed class ControlWriteGuard {
    internal ControlWriteGuard(Action checkResult, Action checkForeground) {
        CheckResult = checkResult;
        CheckForeground = checkForeground;
    }

    internal Action CheckResult { get; }
    internal Action CheckForeground { get; }
}
