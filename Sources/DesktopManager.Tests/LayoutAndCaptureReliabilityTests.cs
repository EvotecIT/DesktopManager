using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace DesktopManager.Tests;

[TestClass]
[DoNotParallelize]
public class LayoutAndCaptureReliabilityTests {
    [TestMethod]
    public void LayoutPlan_DuplicateTitles_AreAmbiguousAndTargetsAreNotReused() {
        WindowPosition saved = Position(1, 100);
        var layout = new WindowLayout { Windows = new() { saved, Position(1, 200) } };
        WindowLayoutPlan ambiguous = WindowManager.BuildLayoutPlan(layout, new[] { Position(1, 10), Position(1, 20) });
        Assert.IsTrue(ambiguous.Windows.All(item => item.Status == WindowLayoutMatchStatus.Ambiguous));
        WindowLayoutPlan oneLive = WindowManager.BuildLayoutPlan(layout, new[] { Position(1, 10) });
        Assert.IsTrue(oneLive.Windows.All(item => item.Status == WindowLayoutMatchStatus.Ambiguous));
        Assert.IsTrue(oneLive.Windows.All(item => item.Window == null));
    }

    [TestMethod]
    public void LayoutPlan_RestartMatching_RequiresDurableProcessAndClassIdentity() {
        var layout = new WindowLayout { Windows = new() { Position(1, 100) } };
        Assert.AreEqual(WindowLayoutMatchStatus.Missing,
            WindowManager.BuildLayoutPlan(layout, new[] { Position(2, 10) }).Windows[0].Status);
        layout.Windows[0].ProcessName = "editor";
        layout.Windows[0].ClassName = "EditorWindow";
        WindowPosition current = Position(2, 10);
        current.ProcessName = "other-app";
        current.ClassName = "EditorWindow";
        Assert.AreEqual(WindowLayoutMatchStatus.Missing,
            WindowManager.BuildLayoutPlan(layout, new[] { current }).Windows[0].Status);
        current.ProcessName = "editor";
        Assert.AreEqual(WindowLayoutMatchStatus.Matched,
            WindowManager.BuildLayoutPlan(layout, new[] { current }).Windows[0].Status);
    }

    [TestMethod]
    public void LayoutPlan_AfterRestartAndTitleChange_FallsBackToTheOnlyWindowOfTheSameApplication() {
        WindowPosition saved = AppWindow(1, 100, "Old page - Browser");
        var layout = new WindowLayout { Windows = new() { saved } };

        WindowLayoutMatch match = WindowManager.BuildLayoutPlan(layout, new[] { AppWindow(2, 10, "New page - Browser") }).Windows[0];
        Assert.AreEqual(WindowLayoutMatchStatus.Matched, match.Status);
        Assert.AreEqual(WindowLayoutMatchMethod.Application, match.Method);

        // Several windows of the application: the title's application suffix decides, otherwise nothing is guessed.
        WindowPosition other = AppWindow(2, 20, "Notes - Editor");
        Assert.AreEqual(new IntPtr(10), WindowManager.BuildLayoutPlan(layout,
            new[] { other, AppWindow(2, 10, "New page - Browser") }).Windows[0].Window!.Handle);
        Assert.AreEqual(WindowLayoutMatchStatus.Ambiguous, WindowManager.BuildLayoutPlan(layout,
            new[] { AppWindow(2, 10, "First - Browser"), AppWindow(2, 20, "Second - Browser") }).Windows[0].Status);
    }

    [TestMethod]
    public void LayoutPlan_FallbackNeverHandsOneLiveWindowToEitherOfTwoSavedWindows() {
        WindowPosition exact = AppWindow(1, 100, "Kept title - Browser");
        var layout = new WindowLayout { Windows = new() {
            AppWindow(1, 300, "Gone - Browser"), AppWindow(1, 200, "Also gone - Browser"), exact } };
        WindowPosition[] live = { AppWindow(1, 10, "Kept title - Browser"), AppWindow(1, 20, "Fresh - Browser") };

        IReadOnlyList<WindowLayoutMatch> plan = WindowManager.BuildLayoutPlan(layout, live).Windows;

        // The exact match is made first even though its entry comes last; the two changed entries can't be told apart.
        Assert.AreEqual(new IntPtr(10), plan[2].Window!.Handle);
        Assert.AreEqual(WindowLayoutMatchMethod.ProcessAndTitle, plan[2].Method);
        Assert.AreEqual(WindowLayoutMatchStatus.Ambiguous, plan[0].Status);
        Assert.AreEqual(WindowLayoutMatchStatus.Ambiguous, plan[1].Status);
    }

    [TestMethod]
    public void LayoutPlan_AllProcessAndTitleMatchesPrecedeTitleFallbacks() {
        WindowPosition early = AppWindow(6, 100, "Document");
        WindowPosition exact = AppWindow(5, 200, "Document");
        WindowPosition live = AppWindow(5, 10, "Document");
        var layout = new WindowLayout { Windows = new() { early, exact } };

        WindowLayoutPlan plan = WindowManager.BuildLayoutPlan(layout, new[] { live });

        Assert.AreEqual(WindowLayoutMatchStatus.Missing, plan.Windows[0].Status);
        Assert.AreSame(live, plan.Windows[1].Window);
        Assert.AreEqual(WindowLayoutMatchMethod.ProcessAndTitle, plan.Windows[1].Method);
    }

    [TestMethod]
    [DataRow("", false, false)]
    [DataRow("other.app", false, false)]
    [DataRow("saved.app", false, true)]
    [DataRow("", true, false)]
    public void LayoutPlan_RequiresKnownApplicationIdentityWhenOneWasCaptured(string liveAppId, bool sameInstance, bool expected) {
        WindowPosition saved = AppWindow(1, 100, "Old page - Browser");
        saved.AppUserModelId = "saved.app";
        WindowPosition live = AppWindow(sameInstance ? 1u : 2u, sameInstance ? 100 : 10, "New page - Browser");
        live.AppUserModelId = liveAppId;

        WindowLayoutMatch match = WindowManager.BuildLayoutPlan(new WindowLayout { Windows = new() { saved } }, new[] { live }).Windows[0];

        Assert.AreEqual(expected ? WindowLayoutMatchStatus.Matched : WindowLayoutMatchStatus.Missing, match.Status);
        if (expected) {
            Assert.AreSame(live, match.Window);
        } else {
            Assert.IsNull(match.Window, "Unverified application identity must not move another window.");
        }
    }

    [TestMethod]
    public void LayoutPlan_RejectsNullEntriesAndSkipsInvalidWindowStates() {
        var layout = new WindowLayout { Windows = new() { null! } };
        Assert.ThrowsExactly<ArgumentException>(() => WindowManager.BuildLayoutPlan(layout, Array.Empty<WindowPosition>()));
        WindowPosition saved = Position(1, 100);
        saved.State = (WindowState)999;
        layout.Windows[0] = saved;
        Assert.AreEqual(WindowLayoutMatchStatus.Invalid,
            WindowManager.BuildLayoutPlan(layout, new[] { Position(1, 10) }).Windows[0].Status);
    }

    [TestMethod]
    public void DisplayResult_Restart_IsNotReportedAsImmediatelyApplied() {
        DisplayModeApplyResult result = MonitorService.InterpretDisplayChange(DisplayChangeConfirmation.Restart, "owned test request");
        Assert.IsTrue(result.RestartRequired);
        Assert.IsFalse(result.Applied);
        Assert.IsTrue(MonitorService.InterpretDisplayChange(DisplayChangeConfirmation.Successful, "owned test request").Applied);
        Assert.ThrowsExactly<InvalidOperationException>(() => MonitorService.InterpretDisplayChange(DisplayChangeConfirmation.BadMode, "owned test request"));
    }

    [TestMethod]
    public async Task WindowWaitAsync_InfiniteWait_CanBeCanceled() {
        using var canceled = new CancellationTokenSource();
        canceled.CancelAfter(100);
        await Assert.ThrowsAsync<OperationCanceledException>(() => new WindowManager().WaitWindowAsync(
            "no-window-" + Guid.NewGuid().ToString("N"), cancellationToken: canceled.Token));
    }

    [TestMethod]
    public void WindowWait_RejectsNegativeTimeout() {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new WindowManager().WaitWindow("absent", -1));
    }

    [TestMethod]
    public void SparseBitmapReads_HandleTheSameBitmapAndPreserveComparisonMetrics() {
        using var image = new Bitmap(80, 80);
        using Graphics graphics = Graphics.FromImage(image);
        graphics.Clear(Color.Black);
        var frame = FrameFixture.FromBitmap(image);
        Assert.IsTrue(ScreenshotService.LooksSuspiciouslyBlack(frame));
        DesktopVisualDifferenceMetrics same = ScreenshotService.CompareFrames(frame, frame);
        Assert.AreEqual(0, same.ChangedSampleCount);
        using var changed = new Bitmap(80, 80);
        using (Graphics changedGraphics = Graphics.FromImage(changed)) { changedGraphics.Clear(Color.White); }
        DesktopVisualDifferenceMetrics different = ScreenshotService.CompareFrames(frame, FrameFixture.FromBitmap(changed));
        Assert.AreEqual(different.SampleCount, different.ChangedSampleCount);
        Assert.AreEqual(255.0, different.AverageDifference);
    }

#if NET8_0_OR_GREATER
    [TestMethod]
    public void SparseBitmapComparison_DoesNotAllocateCopiesOfFourKImages() {
        var first = new DesktopFrame(3840, 2160, new byte[3840 * 2160 * 4]);
        var second = new DesktopFrame(3840, 2160, new byte[3840 * 2160 * 4]);
        ScreenshotService.CompareFrames(first, second);
        long before = GC.GetAllocatedBytesForCurrentThread();
        ScreenshotService.CompareFrames(first, second);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.IsTrue(allocated < 1024 * 1024, $"Sampled comparison allocated {allocated} bytes.");
    }
#endif

    [TestMethod]
    [TestCategory("UITest")]
    public void StrictCapture_LeavesDarkWindowPixelsIntactWhenAnotherOwnedWindowCoversIt() {
        TestHelper.RequireOwnedWindowUiTests();
        using Form target = new NonActivatingTestForm() {
            FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 40, 160, 100), ShowInTaskbar = false
        };
        using Form cover = new NonActivatingTestForm() {
            FormBorderStyle = FormBorderStyle.None, BackColor = Color.Red,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 500, 400), ShowInTaskbar = false, TopMost = true
        };
        target.Show();
        cover.Show();
        cover.Refresh();
        Application.DoEvents();
        DwmFlush();
        WindowCaptureResult strict = ScreenshotService.CaptureWindowDetailed(target.Handle);
        Assert.AreEqual(WindowCaptureBackend.PrintWindow, strict.Backend);
        Assert.IsTrue(strict.IsDark);
        Assert.IsNull(strict.FallbackReason);
        WindowCaptureResult fallback = ScreenshotService.CaptureWindowDetailed(target.Handle,
            new WindowCaptureOptions { AllowDesktopFallback = true });
        Assert.AreEqual(WindowCaptureBackend.Desktop, fallback.Backend);
        Assert.AreEqual("PrintWindowWasDark", fallback.FallbackReason);
        Assert.IsTrue(fallback.Frame.GetPixel(80, 50).R > 200);
        Assert.AreEqual(Color.Red.ToArgb(), fallback.Frame.GetPixel(0, 0).ToArgb());
        Assert.AreEqual(Color.Red.ToArgb(), fallback.Frame.GetPixel(fallback.Frame.Width - 1, fallback.Frame.Height - 1).ToArgb());
        string? artifacts = Environment.GetEnvironmentVariable("DESKTOPMANAGER_TEST_ARTIFACTS");
        if (!string.IsNullOrEmpty(artifacts)) {
            Directory.CreateDirectory(artifacts);
            strict.Frame.SavePng(Path.Combine(artifacts, "strict-black-window.png"));
            fallback.Frame.SavePng(Path.Combine(artifacts, "owned-red-cover-fallback.png"));
        }
    }

    private static WindowPosition Position(uint processId, int left) {
        return new WindowPosition { Handle = new IntPtr(left), ProcessId = processId, Title = "Document",
            Left = left, Top = 0, Right = left + 100, Bottom = 100, State = WindowState.Normal };
    }

    private static WindowPosition AppWindow(uint processId, int left, string title) {
        WindowPosition window = Position(processId, left);
        window.Title = title;
        window.ProcessName = "browser";
        window.ClassName = "BrowserWindow";
        return window;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
