using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests reusable reliable window placement behavior shared by app, CLI, and PowerShell hosts.
/// </summary>
public class WindowPlacementServiceTests {
    [TestMethod]
    public void ResolveCornerMonitor_OffsetRows_UsesVisualCornersRegardlessOfEnumerationOrder() {
        Monitor leftTop = CreateMonitor(7, -1920, 20, 0, 1100);
        Monitor rightTop = CreateMonitor(4, 0, 0, 1920, 1080);
        Monitor leftBottom = CreateMonitor(2, -1920, 1100, 0, 2180);
        Monitor rightBottom = CreateMonitor(5, 0, 1089, 1920, 2169);
        Monitor[] displays = { rightBottom, leftTop, leftBottom, rightTop };

        Assert.AreSame(leftTop, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopLeft));
        Assert.AreSame(rightTop, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight));
        Assert.AreSame(leftBottom, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomLeft));
        Assert.AreSame(rightBottom, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight));
    }

    [TestMethod]
    public void ResolveCornerMonitor_WiderLowerDisplayBesideTallNeighbor_PreservesBothRightCorners() {
        Monitor spanning = CreateMonitor(0, 0, 0, 1200, 2000);
        Monitor upper = CreateMonitor(1, 1200, 0, 2300, 1000);
        Monitor lower = CreateMonitor(2, 1200, 1000, 3100, 2000);
        Monitor[] displays = { lower, upper, spanning };

        Assert.AreSame(upper, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight));
        Assert.AreSame(lower, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight));
        Assert.AreSame(spanning, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomLeft));
    }

    [TestMethod]
    public void ResolveCornerMonitor_SpanningNeighborDoesNotExtendTopRowAcrossLowerDisplays() {
        Monitor spanning = CreateMonitor(0, 0, 0, 1200, 2000);
        Monitor upper = CreateMonitor(1, 1200, 0, 2300, 1000);
        Monitor lower = CreateMonitor(2, 1200, 1000, 2300, 2000);
        Monitor farRight = CreateMonitor(3, 2300, 985, 3400, 1985);
        Monitor[] displays = { spanning, lower, farRight, upper };

        Assert.AreSame(upper, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight));
        Assert.AreSame(farRight, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight));
    }

    [TestMethod]
    public void ResolveCornerMonitor_StaggeredRows_UsesLowestEdgeRegardlessOfRowStart() {
        Monitor wide = CreateMonitor(0, 0, 0, 3840, 2160);
        Monitor middle = CreateMonitor(1, 3840, 1400, 4920, 3320);
        Monitor bridge = CreateMonitor(2, 4920, 1500, 6840, 2580);
        Monitor lowest = CreateMonitor(3, 6840, 2000, 7920, 3920);
        Monitor[] displays = { middle, lowest, wide, bridge };

        Assert.AreSame(lowest, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight));
        Assert.AreSame(wide, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopLeft));
    }

    [TestMethod]
    [DataRow(-1280, 1280, 3, 2, "Bottom Center")]
    [DataRow(-3840, -1280, 4, 2, "Bottom Left")]
    [DataRow(1280, 3840, 3, 4, "Bottom Right")]
    public void ResolveCornerMonitor_SmallDisplayBelowPairs_UsesDisplayThatReachesEachCorner(
        int stripLeft, int stripRight, int bottomLeft, int bottomRight, string stripName) {
        Monitor[] displays = {
            CreateMonitor(0, -3840, 0, 0, 2160),
            CreateMonitor(1, 0, 0, 3840, 2160),
            CreateMonitor(2, 0, 2160, 3840, 4320),
            CreateMonitor(3, -3840, 2160, 0, 4320),
            CreateMonitor(4, stripLeft, 4320, stripRight, 5040)
        };

        Assert.AreEqual(0, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopLeft).Index);
        Assert.AreEqual(1, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight).Index);
        Assert.AreEqual(bottomLeft, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomLeft).Index);
        Assert.AreEqual(bottomRight, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight).Index);

        var names = MonitorTopologySnapshot.FromMonitors(displays, connectedOnly: false).Items
            .ToDictionary(item => item.Monitor.Index, item => item.TopologyName);
        Assert.AreEqual(stripName, names[4]);
        Assert.AreEqual("Bottom Left", names[bottomLeft]);
        Assert.AreEqual("Bottom Right", names[bottomRight]);
    }

    [TestMethod]
    public void ResolveCornerMonitor_SmallDisplayAboveStackedNeighbors_MatchesTopologyLabel() {
        Monitor upper = CreateMonitor(2, 0, 1000, 1000, 2000);
        Monitor[] displays = {
            CreateMonitor(0, -500, 0, 500, 1000),
            CreateMonitor(1, -1000, 1000, 0, 3000),
            upper,
            CreateMonitor(3, 0, 2000, 1000, 3000),
            CreateMonitor(4, -1000, 3000, 0, 4000),
            CreateMonitor(5, 0, 3000, 1000, 4000)
        };

        Assert.AreSame(upper, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight));
        var labelled = MonitorTopologySnapshot.FromMonitors(displays, connectedOnly: false).Items.Single(item => item.TopologyName == "Top Right");
        Assert.AreSame(upper, labelled.Monitor);
    }

    [TestMethod]
    public void TopologyLabels_StackedNeighborsBesideTallDisplay_MatchPlacementCorners() {
        Monitor[] displays = {
            CreateMonitor(0, 0, 0, 1000, 2000),
            CreateMonitor(1, 1000, 0, 2000, 1000),
            CreateMonitor(2, 1000, 1000, 2000, 2000)
        };

        var names = MonitorTopologySnapshot.FromMonitors(displays, connectedOnly: false).Items
            .ToDictionary(item => item.Monitor.Index, item => item.TopologyName);
        Assert.AreEqual("Top Left", names[0]);
        Assert.AreEqual("Top Right", names[1]);
        Assert.AreEqual("Bottom Right", names[2]);
        Assert.AreEqual(1, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.TopRight).Index);
        Assert.AreEqual(2, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight).Index);
    }

    [TestMethod]
    public void ResolveCornerMonitor_SmallDisplayBelowSinglePair_StaysReachable() {
        Monitor laptop = CreateMonitor(2, 960, 1080, 2880, 2160);
        Monitor[] displays = { CreateMonitor(0, 0, 0, 1920, 1080), CreateMonitor(1, 1920, 0, 3840, 1080), laptop };

        Assert.AreSame(laptop, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomLeft));
        Assert.AreSame(laptop, WindowPlacementService.ResolveCornerMonitor(displays, WindowMonitorTargetKind.BottomRight));
    }

    [TestMethod]
    public void ResolveCornerMonitor_SingleAndAlignedDisplays_UseEndsOfRow() {
        Monitor left = CreateMonitor(5, -1200, 0, 0, 900);
        Monitor right = CreateMonitor(2, 0, 0, 1200, 900);
        foreach (var target in new[] { WindowMonitorTargetKind.TopLeft, WindowMonitorTargetKind.TopRight,
            WindowMonitorTargetKind.BottomLeft, WindowMonitorTargetKind.BottomRight }) {
            Assert.AreSame(left, WindowPlacementService.ResolveCornerMonitor(new[] { left }, target));
            var expected = target is WindowMonitorTargetKind.TopLeft or WindowMonitorTargetKind.BottomLeft ? left : right;
            Assert.AreSame(expected, WindowPlacementService.ResolveCornerMonitor(new[] { right, left }, target));
        }
    }

    [TestMethod]
    public void ResolveAdjacentMonitor_ReadsRowsAndWraps() {
        Monitor topLeft = CreateMonitor(7, -1920, 0, 0, 1080);
        Monitor topRight = CreateMonitor(4, 0, 0, 1920, 1080);
        Monitor bottom = CreateMonitor(2, -1920, 1080, 0, 2160);
        Monitor[] displays = { bottom, topRight, topLeft };

        Assert.AreSame(topRight, WindowPlacementService.ResolveAdjacentMonitor(displays, topLeft, WindowMonitorTargetKind.Next));
        Assert.AreSame(bottom, WindowPlacementService.ResolveAdjacentMonitor(displays, topRight, WindowMonitorTargetKind.Next));
        Assert.AreSame(topLeft, WindowPlacementService.ResolveAdjacentMonitor(displays, bottom, WindowMonitorTargetKind.Next));
        Assert.AreSame(bottom, WindowPlacementService.ResolveAdjacentMonitor(displays, topLeft, WindowMonitorTargetKind.Previous));
        Assert.AreSame(topLeft, WindowPlacementService.ResolveAdjacentMonitor(new[] { topLeft }, topLeft, WindowMonitorTargetKind.Next));
    }

    [TestMethod]
    public void ResolveAdjacentMonitor_StepsOverSkippedDisplays() {
        Monitor topLeft = CreateMonitor(7, -1920, 0, 0, 1080);
        Monitor topRight = CreateMonitor(4, 0, 0, 1920, 1080);
        Monitor bottom = CreateMonitor(2, -1920, 1080, 0, 2160);
        Monitor[] displays = { bottom, topRight, topLeft };

        Assert.AreSame(topLeft, WindowPlacementService.ResolveAdjacentMonitor(displays, topRight, WindowMonitorTargetKind.Next, new[] { 2 }));
        Assert.AreSame(topRight, WindowPlacementService.ResolveAdjacentMonitor(displays, topLeft, WindowMonitorTargetKind.Previous, new[] { 2 }));
        // A window that is already on a skipped display can still leave it.
        Assert.AreSame(topLeft, WindowPlacementService.ResolveAdjacentMonitor(displays, bottom, WindowMonitorTargetKind.Next, new[] { 2 }));
        Assert.AreSame(topRight, WindowPlacementService.ResolveAdjacentMonitor(displays, topRight, WindowMonitorTargetKind.Next, new[] { 2, 7 }));
    }

    [TestMethod]
    public void CurrentMonitor_CenterInStaggeredGap_UsesLargestIntersectionInsteadOfStaleIndex() {
        Monitor first = CreateMonitor(0, 0, 0, 1920, 1080);
        Monitor second = CreateMonitor(1, 1920, 900, 3840, 1980);
        var window = new WindowInfo { Left = 1900, Top = 400, Right = 2700, Bottom = 1200, MonitorIndex = 0 };

        Assert.AreSame(second, WindowMonitorResolver.Resolve(window, new[] { first, second }));
    }

    [TestMethod]
    public void CurrentMonitor_OffScreen_UsesNearestValidMonitorAndKeepsMissingIdentityUnknown() {
        Monitor first = CreateMonitor(0, 0, 0, 1920, 1080);
        Monitor second = CreateMonitor(1, -1920, 0, 0, 1080);
        Monitor empty = CreateMonitor(2, 0, 0, 0, 0);
        var window = new WindowInfo { Left = -2500, Top = 200, Right = -2300, Bottom = 500 };

        Assert.AreEqual(-1, window.MonitorIndex);
        Assert.AreSame(second, WindowMonitorResolver.Resolve(window, new[] { empty, first, second }));
        Assert.IsNull(WindowMonitorResolver.Resolve(window, new[] { empty }));
    }

    [TestMethod]
    /// <summary>
    /// Side-by-side monitors with different heights should still resolve as one row.
    /// </summary>
    public void GroupMonitorRows_SideBySideDifferentHeights_KeepsSingleRow() {
        Monitor left = CreateMonitor(1, 0, 0, 1920, 1080);
        Monitor right = CreateMonitor(2, 1920, 0, 3840, 1440);

        IReadOnlyList<IReadOnlyList<Monitor>> rows = WindowPlacementService.GroupMonitorRows(new[] { left, right });

        Assert.AreEqual(1, rows.Count);
        CollectionAssert.AreEqual(new[] { 1, 2 }, rows[0].Select(monitor => monitor.Index).ToArray());
    }

    [TestMethod]
    /// <summary>
    /// Corner monitor targets should not merge stacked monitors through a tall spanning neighbor.
    /// </summary>
    public void ResolveCornerMonitor_SpanningMonitor_SelectsGeometricCorner() {
        Monitor leftTall = CreateMonitor(1, 0, 0, 1920, 2160);
        Monitor topRight = CreateMonitor(2, 1920, 0, 3840, 1080);
        Monitor bottomRight = CreateMonitor(3, 1920, 1080, 3840, 2160);

        Monitor resolvedTopRight = WindowPlacementService.ResolveCornerMonitor(
            new[] { leftTall, topRight, bottomRight },
            WindowMonitorTargetKind.TopRight);
        Monitor resolvedBottomRight = WindowPlacementService.ResolveCornerMonitor(
            new[] { leftTall, topRight, bottomRight },
            WindowMonitorTargetKind.BottomRight);

        Assert.AreEqual(2, resolvedTopRight.Index);
        Assert.AreEqual(3, resolvedBottomRight.Index);
    }

    [TestMethod]
    /// <summary>
    /// Restore verification should require a normal restored window state.
    /// </summary>
    public void IsExpectedPlacement_RestoreRequiresNormalState() {
        WindowPlacementRequest request = new() {
            Placement = WindowPlacementKind.Restore
        };
        WindowInfo maximized = new() {
            State = WindowState.Maximize
        };
        WindowInfo restored = new() {
            State = WindowState.Normal
        };

        Assert.IsFalse(WindowPlacementService.IsExpectedPlacement(maximized, request, monitor: null));
        Assert.IsTrue(WindowPlacementService.IsExpectedPlacement(restored, request, monitor: null));
    }

    [TestMethod]
    [DataRow(7, true)]
    [DataRow(11, false)]
    public void IsExpectedPlacement_HalfUsesVisibleFrameAndTheDpiUnawareEdgeClamp(int border, bool perMonitorAware) {
        Monitor monitor = CreateMonitor(1, 0, 0, 1920, 1080, 0, 0, 1920, 1040);
        var request = new WindowPlacementRequest { Placement = WindowPlacementKind.LeftHalf, GeometryTolerancePixels = 10 };
        var window = new WindowInfo { MonitorIndex = 1, Left = perMonitorAware ? -border : 0, Top = 0, Right = 960 + border, Bottom = 1040 + border };
        var frame = new RECT { Left = perMonitorAware ? 0 : border, Top = 0, Right = 960, Bottom = 1040 };

        Assert.IsTrue(WindowPlacementService.IsExpectedPlacement(window, request, monitor, frame, perMonitorAware));
        frame.Right += 11;
        Assert.IsFalse(WindowPlacementService.IsExpectedPlacement(window, request, monitor, frame, perMonitorAware));
    }

    [TestMethod]
    /// <summary>
    /// Restore and exact rectangle placements do not need target monitor resolution.
    /// </summary>
    public void RequiresTargetMonitor_RestoreAndExactRectangle_ReturnsFalse() {
        Assert.IsFalse(WindowPlacementService.RequiresTargetMonitor(WindowPlacementKind.Restore));
        Assert.IsFalse(WindowPlacementService.RequiresTargetMonitor(WindowPlacementKind.ExactRectangle));
        Assert.IsTrue(WindowPlacementService.RequiresTargetMonitor(WindowPlacementKind.Maximize));
        Assert.IsTrue(WindowPlacementService.RequiresTargetMonitor(WindowPlacementKind.LeftHalf));
        Assert.IsTrue(WindowPlacementService.RequiresTargetMonitor(WindowPlacementKind.RightHalf));
    }

    [TestMethod]
    /// <summary>
    /// Semantic window placements should use the monitor work area so taskbars are not covered.
    /// </summary>
    public void GetPlacementBounds_WorkAreaAvailable_UsesWorkArea() {
        Monitor monitor = CreateMonitor(
            1,
            left: 0,
            top: 0,
            right: 1920,
            bottom: 1080,
            workLeft: 0,
            workTop: 0,
            workRight: 1920,
            workBottom: 1040);

        RECT bounds = WindowPlacementService.GetPlacementBounds(monitor);

        Assert.AreEqual(0, bounds.Left);
        Assert.AreEqual(0, bounds.Top);
        Assert.AreEqual(1920, bounds.Right);
        Assert.AreEqual(1040, bounds.Bottom);
    }

    [TestMethod]
    /// <summary>
    /// Monitors without work-area metadata fall back to the full monitor bounds.
    /// </summary>
    public void GetPlacementBounds_WorkAreaMissing_UsesMonitorBounds() {
        Monitor monitor = CreateMonitor(1, 0, 0, 1920, 1080);

        RECT bounds = WindowPlacementService.GetPlacementBounds(monitor);

        Assert.AreEqual(0, bounds.Left);
        Assert.AreEqual(0, bounds.Top);
        Assert.AreEqual(1920, bounds.Right);
        Assert.AreEqual(1080, bounds.Bottom);
    }

    [TestMethod]
    /// <summary>
    /// Exact rectangle placements should reject non-positive sizes before mutating a window.
    /// </summary>
    public void Apply_ExactRectangleWithZeroWidth_Throws() {
        var service = new WindowPlacementService();

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => service.Apply(new WindowPlacementRequest {
            Placement = WindowPlacementKind.ExactRectangle,
            ExactLeft = 0,
            ExactTop = 0,
            ExactWidth = 0,
            ExactHeight = 100
        }));
    }

    [TestMethod]
    /// <summary>
    /// Child/session-surface handles are normalized to the root window before placement.
    /// </summary>
    public void Apply_ChildHandleExactRectangle_MovesRootWindow() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }
        TestHelper.RequireOwnedWindowMutationTests();

        using WinFormsWindowHarness harness = WinFormsWindowHarness.Create(
            "DesktopManager Placement Service Harness",
            form => {
                Button button = new() {
                    Text = "Hosted Session Surface",
                    Dock = DockStyle.Fill
                };
                form.Controls.Add(button);
            });

        Control child = harness.Form.Controls[0];
        Assert.AreNotEqual(IntPtr.Zero, child.Handle);

        var manager = new WindowManager();
        WindowPosition original = manager.GetWindowPosition(harness.Window);
        int left = original.Left + 17;
        int top = original.Top + 19;
        const int width = 420;
        const int height = 260;

        try {
            var service = new WindowPlacementService();
            WindowPlacementResult result = service.Apply(new WindowPlacementRequest {
                TargetWindowHandle = child.Handle,
                Placement = WindowPlacementKind.ExactRectangle,
                ExactLeft = left,
                ExactTop = top,
                ExactWidth = width,
                ExactHeight = height,
                VerifyAfterAction = true,
                GeometryTolerancePixels = 12,
                VerificationTimeoutMilliseconds = 1000,
                VerificationIntervalMilliseconds = 25
            });

            Assert.IsTrue(result.Verified);
            Assert.AreEqual(harness.Form.Handle, result.ResolvedHandle);
            Assert.AreEqual(harness.Form.Handle, result.Window.Handle);
            Assert.IsTrue(result.Snapshots.Count >= 4);
            Assert.IsTrue(Math.Abs(result.Window.Left - left) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Top - top) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Width - width) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Height - height) <= 12);
        } finally {
            manager.SetWindowPosition(harness.Window, original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top);
        }
    }

    [TestMethod]
    /// <summary>
    /// Exact rectangle placements must allow -1 coordinates for monitors left of or above the primary display.
    /// </summary>
    public void Apply_ExactRectangleWithMinusOneCoordinate_MovesToRequestedCoordinate() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }
        TestHelper.RequireOwnedWindowMutationTests();

        using WinFormsWindowHarness harness = WinFormsWindowHarness.Create("DesktopManager Exact Negative Coordinate Harness");

        var manager = new WindowManager();
        WindowPosition original = manager.GetWindowPosition(harness.Window);
        const int left = -1;
        int top = original.Top + 23;
        const int width = 420;
        const int height = 260;

        try {
            var service = new WindowPlacementService();
            WindowPlacementResult result = service.Apply(new WindowPlacementRequest {
                TargetWindowHandle = harness.Window.Handle,
                Placement = WindowPlacementKind.ExactRectangle,
                ExactLeft = left,
                ExactTop = top,
                ExactWidth = width,
                ExactHeight = height,
                VerifyAfterAction = true,
                GeometryTolerancePixels = 12,
                VerificationTimeoutMilliseconds = 1000,
                VerificationIntervalMilliseconds = 25
            });

            Assert.IsTrue(result.Verified);
            Assert.IsTrue(Math.Abs(result.Window.Left - left) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Top - top) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Width - width) <= 12);
            Assert.IsTrue(Math.Abs(result.Window.Height - height) <= 12);
        } finally {
            manager.SetWindowRectangle(harness.Window, original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top);
        }
    }

    [TestMethod]
    /// <summary>
    /// DesktopAutomationService exposes the same reusable placement engine.
    /// </summary>
    public void ApplyWindowPlacement_AutomationService_UsesPlacementEngine() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }
        TestHelper.RequireOwnedWindowMutationTests();

        using WinFormsWindowHarness harness = WinFormsWindowHarness.Create("DesktopManager Automation Placement Harness");

        var manager = new WindowManager();
        WindowPosition original = manager.GetWindowPosition(harness.Window);

        try {
            var automation = new DesktopAutomationService();
            WindowPlacementResult result = automation.ApplyWindowPlacement(new WindowPlacementRequest {
                TargetWindowHandle = harness.Window.Handle,
                Placement = WindowPlacementKind.Restore,
                VerifyAfterAction = true
            });

            Assert.IsTrue(result.Verified);
            Assert.AreEqual(harness.Window.Handle, result.ResolvedHandle);
        } finally {
            manager.SetWindowPosition(harness.Window, original.Left, original.Top, original.Right - original.Left, original.Bottom - original.Top);
        }
    }

    private static Monitor CreateMonitor(
        int index,
        int left,
        int top,
        int right,
        int bottom,
        int? workLeft = null,
        int? workTop = null,
        int? workRight = null,
        int? workBottom = null) {
        string deviceId = $"DISPLAY{index}";
        RECT rect = new() {
            Left = left,
            Top = top,
            Right = right,
            Bottom = bottom
        };
        RECT workArea = new() {
            Left = workLeft ?? 0,
            Top = workTop ?? 0,
            Right = workRight ?? 0,
            Bottom = workBottom ?? 0
        };

        return new Monitor(new MonitorService(new StubDesktopManager(new Dictionary<string, RECT> {
            [deviceId] = rect
        }))) {
            Index = index,
            DeviceId = deviceId,
            DeviceName = $"\\\\.\\DISPLAY{index}",
            StateFlags = DisplayDeviceStateFlags.AttachedToDesktop,
            Rect = rect,
            WorkArea = workArea
        };
    }
}
