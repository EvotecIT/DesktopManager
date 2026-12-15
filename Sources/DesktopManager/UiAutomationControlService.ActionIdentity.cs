using System;

namespace DesktopManager;

internal sealed partial class UiAutomationControlService {
    internal WindowControlInfo? ResolveActionId(WindowInfo window, string automationId, int timeoutMilliseconds) {
        if (timeoutMilliseconds <= 0) {
            return null;
        }
        try {
            return RunInSta(service => service.FindActionElement(window.Handle, window.ProcessId, automationId).Control,
                window.Handle, invocationTimeoutMilliseconds: timeoutMilliseconds);
        } catch (System.Reflection.TargetInvocationException) {
            // On .NET Framework the provider can disappear while a reflected property is being read.
            return null;
        }
    }

    // General discovery may reuse a snapshot or stop at a preferred subtree. Neither
    // establishes uniqueness at the time of a verified action.
    private (object? Element, WindowControlInfo? Control) FindActionElement(IntPtr window, uint pid, string automationId) {
        var children = new ControlEnumerator().EnumerateControlMetadata(window);
        WindowControlInfo? match = null;
        object? element = null;
        foreach (var root in GetSearchRootHandles(window, children)) {
            if (root != window && MonitorNativeMethods.GetAncestor(root, MonitorNativeMethods.GA_ROOT) != window) {
                return default;
            }
            foreach (var candidate in EnumerateElementsForRoot(root, includeRoot: root != window, exactRoot: true)) {
                var current = GetAutomationProperty(candidate, "Current");
                if (current == null) {
                    return default;
                }
                if (ReadString(current, "AutomationId") != automationId) {
                    continue;
                }
                int owner = ReadInt32(current, "ProcessId");
                if (owner <= 0 || owner != pid) {
                    return default;
                }
                var info = CreateControlInfo(candidate, readValue: false);
                if (info == null || info.AutomationId != automationId || string.IsNullOrEmpty(info.RuntimeId)) {
                    return default;
                }
                info.ActionProcessId = pid;
                info.ParentWindowHandle = window;
                if (match != null && !MatchesActionIdentity(match, info)) {
                    return default;
                }
                match = info;
                element = candidate;
            }
        }
        return (element, match);
    }

    internal static bool MatchesActionIdentity(WindowControlInfo expected, WindowControlInfo? live) =>
        live != null && expected.ActionProcessId > 0 && live.ActionProcessId == expected.ActionProcessId &&
        expected.ParentWindowHandle == live.ParentWindowHandle && live.Handle == expected.Handle &&
        !string.IsNullOrEmpty(expected.RuntimeId) && live.RuntimeId == expected.RuntimeId &&
        live.AutomationId == expected.AutomationId && live.IsPassword == expected.IsPassword;
}
