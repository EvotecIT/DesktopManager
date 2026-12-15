using System;
using System.Collections.Generic;

namespace DesktopManager;

internal sealed partial class UiAutomationControlService {
    // Discovery can reuse a preferred subtree for 750 ms. A change report needs a
    // fresh, exact root and must exclude controls belonging to other processes.
    internal List<WindowControlInfo> ReadInventory(IntPtr window, uint processId) =>
        RunInSta(service => service.ReadInventoryCore(window, processId), window);

    private List<WindowControlInfo> ReadInventoryCore(IntPtr window, uint processId) {
        var controls = new List<WindowControlInfo>();
        foreach (object child in EnumerateElementsForRoot(window, includeRoot: false, exactRoot: true)) {
            var current = GetAutomationProperty(child, "Current");
            if (current == null || ReadInt32(current, "ProcessId") != processId ||
                !DesktopControlSelector.ValidSelector(IntPtr.Zero, ReadString(current, "AutomationId"))) {
                continue;
            }
            var control = CreateControlInfo(child, readValue: false);
            if (control != null && DesktopControlSelector.ValidSelector(IntPtr.Zero, control.AutomationId)) {
                controls.Add(control);
            }
        }
        return controls;
    }
}
