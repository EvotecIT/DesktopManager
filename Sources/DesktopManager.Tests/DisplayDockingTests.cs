#if NET8_0_OR_GREATER
using DesktopManager.App.Core;

namespace DesktopManager.Tests;

[TestClass]
public class DisplayDockingTests {
    private static readonly MonitorPosition Primary = new(0, 0, 1920, 1080);

    [TestMethod]
    public void Attach_FarDrop_ClosesTheGap() {
        AssertAt(1920, 200, DisplayDocking.Attach(new[] { Primary }, At(5000, 200), 100));
        AssertAt(1920, 0, DisplayDocking.Attach(new[] { Primary }, At(5000, 60), 100));
    }

    [TestMethod]
    public void Attach_DropOnAnotherDisplay_UsesTheClosestFreeEdge() {
        AssertAt(1920, 0, DisplayDocking.Attach(new[] { Primary }, At(1500, 20), 100));
        // The right edge of the primary display is taken.
        AssertAt(3840, 0, DisplayDocking.Attach(new[] { Primary, At(1920, 0) }, At(3000, 0), 100));
    }

    [TestMethod]
    public void Attach_DroppedOffsetTakenByANeighbor_StaysOnThatEdge() =>
        AssertAt(1920, 0, DisplayDocking.Attach(new[] { Primary, At(1920, -1080) }, At(1700, -200), 128));

    [TestMethod]
    public void Attach_DropBeyondACorner_SharesPartOfAnEdge() {
        MonitorPosition result = DisplayDocking.Attach(new[] { Primary }, At(2500, 1700), 100)!;

        Assert.IsTrue(DisplayDocking.AllTouch(new[] { Primary, result }));
        Assert.IsTrue(result.Left < Primary.Right && result.Top == Primary.Bottom || result.Top < Primary.Bottom && result.Left == Primary.Right);
    }

    [TestMethod]
    public void Attach_DisplayBetweenTwoOthers_KeepsThemConnected() {
        MonitorPosition far = At(3840, 0);

        // Only the slot between the two keeps every display connected.
        AssertAt(1920, 0, DisplayDocking.Attach(new[] { Primary, far }, At(1920, 40), 100));
        MonitorPosition? moved = DisplayDocking.Attach(new[] { Primary, far }, At(-1920, 0), 100);
        Assert.IsTrue(moved == null || DisplayDocking.AllTouch(new[] { Primary, far, moved }));
    }

    [TestMethod]
    public void Attach_NarrowDisplayCannotBridgeTheGap_IsRefused() =>
        Assert.IsNull(DisplayDocking.Attach(new[] { Primary, At(9000, 0) }, At(-1920, 0), 100));

    private static MonitorPosition At(int left, int top) => new(left, top, left + 1920, top + 1080);

    private static void AssertAt(int left, int top, MonitorPosition? actual) {
        Assert.IsNotNull(actual);
        Assert.AreEqual((left, top), (actual.Left, actual.Top));
    }
}
#endif
