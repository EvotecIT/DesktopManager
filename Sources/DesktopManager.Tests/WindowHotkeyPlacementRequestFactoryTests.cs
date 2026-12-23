#if NET8_0_OR_GREATER
using DesktopManager.App.Core;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests where a saved action sends a window when its display is missing.
/// </summary>
public class WindowHotkeyPlacementRequestFactoryTests {
    [TestMethod]
    public void SavedDisplay_UsesCurrentDisplayWhileDisconnected() {
        var action = new WindowHotkeyActionDefinition {
            Monitor = MonitorTargets.TopRight, MonitorIndex = 3, MonitorStableKey = "edid:TEST", Placement = WindowPlacements.Maximize
        };

        var missing = WindowHotkeyPlacementRequestFactory.Create(action, IntPtr.Zero, _ => null);
        Assert.AreEqual(WindowMonitorTargetKind.Current, missing.MonitorTarget);
        Assert.IsNull(missing.MonitorIndex);

        Assert.AreEqual(1, WindowHotkeyPlacementRequestFactory.Create(action, IntPtr.Zero, _ => 1).MonitorIndex);

        action.MonitorStableKey = null;
        action.MonitorIndex = null;
        Assert.AreEqual(WindowMonitorTargetKind.TopRight, WindowHotkeyPlacementRequestFactory.Create(action, IntPtr.Zero).MonitorTarget);
    }
}
#endif
