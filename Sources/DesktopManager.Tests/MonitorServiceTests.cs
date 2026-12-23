using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Test class for MonitorServiceTests.
/// </summary>
public class MonitorServiceTests {
    [TestMethod]
    [DoNotParallelize]
    public void SetWallpaperFromUrl_StaTimeout_CancelsDownloadAndRejectsLateImage() {
        var native = new FakeDesktopManager();
        var download = new DelayedDownloadMonitorService(native);
        using var disposed = new ManualResetEvent(false);
        using var image = new DownloadedImage(disposed);
        Exception? failure = null;
        var caller = new Thread(() => {
            SynchronizationContext.SetSynchronizationContext(new DownloadTimeoutContext());
            try {
                Assert.ThrowsExactly<NativeOperationOutcomeUnknownException>(() =>
                    download.SetWallpaperFromUrl("test-monitor", "https://example.invalid/wallpaper.png"));
            } catch (Exception exception) { failure = exception; }
            finally { SynchronizationContext.SetSynchronizationContext(null); }
        }) { IsBackground = true };
        caller.SetApartmentState(ApartmentState.STA);
        caller.Start();
        try {
            Assert.IsTrue(caller.Join(5000), "The synchronous caller must leave the stalled download wait.");
            if (failure != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw(); }
            Assert.IsTrue(download.Token.IsCancellationRequested, "A timed-out caller must cancel the network operation.");
            // Network completion can race cancellation; the image must still be rejected before application.
            download.Completion.SetResult(image);
            Assert.IsTrue(disposed.WaitOne(5000), "The late image must be retired by the asynchronous operation.");
            Assert.AreEqual(0, native.SetWallpaperCalls.Count, "A cancelled download must not apply a late image.");
        } finally {
            download.Completion.TrySetCanceled();
        }
    }

    private sealed class DelayedDownloadMonitorService : MonitorService {
        internal readonly TaskCompletionSource<MemoryStream> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken Token;
        internal DelayedDownloadMonitorService(IDesktopManager native) : base(native) { }
        internal override Task<MemoryStream> DownloadWallpaperAsync(Uri uri, CancellationToken cancellationToken) {
            Token = cancellationToken;
            return Completion.Task;
        }
    }

    private sealed class DownloadedImage : MemoryStream {
        private readonly EventWaitHandle _disposed;
        internal DownloadedImage(EventWaitHandle disposed) : base(new byte[] { 1, 2, 3 }) => _disposed = disposed;
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) { _disposed.Set(); }
        }
    }

    private sealed class DownloadTimeoutContext : SynchronizationContext {
        internal DownloadTimeoutContext() => SetWaitNotificationRequired();
        public override int Wait(IntPtr[] handles, bool waitAll, int millisecondsTimeout) => WaitHandle.WaitTimeout;
    }

    private static string CreateHistoryPath() {
        return Path.Combine(
            Path.GetTempPath(),
            "DesktopManager.Tests",
            nameof(MonitorServiceTests),
            Guid.NewGuid().ToString("N"),
            "wallpaper-history.json");
    }

    private static void WithIsolatedWallpaperHistory(Action<string> action) {
        string historyPath = CreateHistoryPath();
        Environment.SetEnvironmentVariable("DESKTOPMANAGER_HISTORY_PATH", historyPath);
        try {
            action(historyPath);
        }
        finally {
            Environment.SetEnvironmentVariable("DESKTOPMANAGER_HISTORY_PATH", null);
            string? directory = Path.GetDirectoryName(historyPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) {
                Directory.Delete(directory, true);
            }
        }
    }

    [TestMethod]
    /// <summary>
    /// Test for Constructor_DoesNotCallEnable.
    /// </summary>
    public void Constructor_DoesNotCallEnable() {
        var fake = new FakeDesktopManager();
        _ = new MonitorService(fake);
        Assert.IsFalse(fake.EnableCalled);
    }

    [TestMethod]
    public void GetMonitors_UnavailableSlot_PreservesOtherWallpaperIdentities() {
        WithIsolatedWallpaperHistory(_ => {
            var native = new FakeDesktopManager { DevicePathCount = 3 };
            native.DevicePaths[0] = "connected-before";
            native.DevicePaths[1] = "disconnected";
            native.DevicePaths[2] = "connected-after";
            native.ReadBounds = id => id == "disconnected"
                ? throw new System.Runtime.InteropServices.COMException("Monitor is disconnected", unchecked((int)0x80004005))
                : new RECT { Right = 100, Bottom = 100 };

            var monitors = new MonitorService(native).GetMonitors();

            CollectionAssert.AreEqual(new[] { "connected-before", "disconnected", "connected-after" }, monitors.Select(m => m.DeviceId).ToArray());
            Assert.IsFalse(monitors[1].IsConnected);
            CollectionAssert.AreEqual(new[] { "connected-before", "connected-after" }, native.GetWallpaperIds);
        });
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaper_ForwardsCall.
    /// </summary>
    public void SetWallpaper_ForwardsCall() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        service.SetWallpaper("mon", "wall");
        Assert.AreEqual(("mon", "wall"), fake.SetWallpaperCalls[0]);
        Assert.IsTrue(fake.EnableCalled);
    }

    [TestMethod]
    /// <summary>
    /// Test for GetWallpaper_ForwardsCall.
    /// </summary>
    public void GetWallpaper_ForwardsCall() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        var result = service.GetWallpaper("m");
        Assert.AreEqual("wall", result);
        Assert.AreEqual("m", fake.GetWallpaperIds[0]);
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaper_ByIndex_UsesDevicePath.
    /// </summary>
    public void SetWallpaper_ByIndex_UsesDevicePath() {
        WithIsolatedWallpaperHistory(_ => {
            var fake = new FakeDesktopManager();
            fake.DevicePaths[0] = "dev";
            var service = new MonitorService(fake);

            service.SetWallpaper(0, "w");

            Assert.AreEqual(("dev", "w"), fake.SetWallpaperCalls[0]);
            CollectionAssert.AreEqual(new[] { "w" }, WallpaperHistory.GetHistory());
        });
    }

    [TestMethod]
    /// <summary>
    /// A valid monitor slot without a device ID should use the session-wide wallpaper fallback.
    /// </summary>
    public void SetWallpaper_ByIndex_NullDevicePath_FallsBackToSystemWallpaper() {
        WithIsolatedWallpaperHistory(_ => {
            var fake = new FakeDesktopManager { DevicePathCount = 2 };
            fake.DevicePaths[0] = null!;
            fake.DevicePaths[1] = "other-monitor";
            var service = new RecordingMonitorService(fake);

            service.SetWallpaper(0, "img");

            CollectionAssert.AreEqual(new[] { "img" }, service.SystemWallpaperPaths);
            Assert.AreEqual(0, fake.SetWallpaperCalls.Count);
            CollectionAssert.AreEqual(new[] { "img" }, WallpaperHistory.GetHistory());
        });
    }

    [TestMethod]
    /// <summary>
    /// Stream-based wallpaper updates should use the same null-device fallback and leave Windows a readable file.
    /// </summary>
    public void SetWallpaper_ByIndexStream_NullDevicePath_FallsBackAndKeepsImage() {
        using var state = new TemporaryStateRoot();
        var fake = new FakeDesktopManager { DevicePathCount = 2 };
        fake.DevicePaths[0] = null!;
        fake.DevicePaths[1] = "other-monitor";
        var service = new RecordingMonitorService(fake);
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        service.SetWallpaper(0, stream);

        Assert.HasCount(1, service.SystemWallpaperPaths);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(service.SystemWallpaperPaths[0]));
        Assert.AreEqual(0, fake.SetWallpaperCalls.Count);
    }

    [TestMethod]
    /// <summary>
    /// URL-based wallpaper updates should download once and use the direct system fallback for a null device ID.
    /// </summary>
    public void SetWallpaperFromUrl_ByIndex_NullDevicePath_UsesSystemFallback() {
        using var state = new TemporaryStateRoot();
        WithIsolatedWallpaperHistory(_ => {
            var fake = new FakeDesktopManager { DevicePathCount = 2 };
            fake.DevicePaths[0] = null!;
            fake.DevicePaths[1] = "other-monitor";
            var service = new RecordingMonitorService(fake);
            const string url = "https://example.test/wallpaper.bmp";

            service.SetWallpaperFromUrl(0, url);

            Assert.HasCount(1, service.SystemWallpaperPaths);
            Assert.IsTrue(File.Exists(service.SystemWallpaperPaths[0]));
            Assert.AreEqual(0, fake.SetWallpaperCalls.Count);
            CollectionAssert.AreEqual(new[] { url }, WallpaperHistory.GetHistory());
        });
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaper_ByIndex_MissingPathDoesNotFallBackGlobally.
    /// </summary>
    public void SetWallpaper_ByIndex_MissingPathDoesNotFallBackGlobally() {
        WithIsolatedWallpaperHistory(historyPath => {
            var fake = new FakeDesktopManager();
            var service = new MonitorService(fake);

            service.SetWallpaper(1, "img");

            Assert.AreEqual(0, fake.SetWallpaperCalls.Count);
            Assert.IsFalse(fake.EnableCalled);
            Assert.IsFalse(File.Exists(historyPath));
            Assert.AreEqual(0, WallpaperHistory.GetHistory().Count);
        });
    }


    [TestMethod]
    /// <summary>
    /// Windows reads the applied path again after sign-in and display changes, so the image must still be there.
    /// </summary>
    public void SetWallpaper_FromStream_KeepsOneReadableCopyOfTheAppliedImage() {
        using var state = new TemporaryStateRoot();
        var fake = new FakeDesktopManager();
        var service = new RecordingMonitorService(fake);
        byte[] image = { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        using var ms = new MemoryStream(image);

        service.SetWallpaper("mon", ms);
        service.SetWallpaper("mon", ms);

        string path = fake.SetWallpaperCalls[0].path;
        CollectionAssert.AreEqual(image, File.ReadAllBytes(path));
        Assert.AreEqual(".png", Path.GetExtension(path));
        Assert.AreEqual(path, fake.SetWallpaperCalls[1].path);
        Assert.HasCount(1, StoredImages());
    }

    [TestMethod]
    /// <summary>
    /// Cleanup must never take away an image that a display still shows, however old it is.
    /// </summary>
    public void SetWallpaper_FromStream_PrunesOldImagesButKeepsAssignedOnes() {
        using var state = new TemporaryStateRoot();
        var native = new AssignedWallpaperDesktopManager();
        native.DevicePaths[0] = "mon";
        var service = new RecordingMonitorService(native);
        string unrelated = Path.Combine(DesktopStateStore.RootDirectory, "wallpapers", "holiday.jpg");
        var applied = new List<string>();
        DateTime start = DateTime.UtcNow.AddDays(-30);
        for (byte i = 0; i < WallpaperImageStore.RetainedImages + 3; i++) {
            using var image = new MemoryStream(new[] { i });
            service.SetWallpaper("mon", image);
            string path = native.SetWallpaperCalls[i].path;
            applied.Add(path);
            File.SetLastWriteTimeUtc(path, start.AddMinutes(i));
            if (i == 0) {
                native.Assigned = path;
                File.WriteAllText(unrelated, "not ours");
                File.SetLastWriteTimeUtc(unrelated, start.AddDays(-1));
            }
        }

        Assert.IsTrue(File.Exists(applied[0]), "The oldest image is still assigned to a display.");
        Assert.IsFalse(File.Exists(applied[1]), "An old, unassigned image must be removed.");
        Assert.IsTrue(applied.Skip(3).All(File.Exists), "The most recent images must stay.");
        Assert.IsTrue(File.Exists(unrelated), "Files the store did not create must stay.");
    }

    [TestMethod]
    [DataRow("monitor")]
    [DataRow("system")]
    [DataRow("lock")]
    /// <summary>
    /// Cleanup must be skipped when it cannot know that an older image is unused.
    /// </summary>
    public void SetWallpaper_FromStream_KeepsEveryImageWhenCleanupCannotBeTrusted(string obstacle) {
        using var state = new TemporaryStateRoot();
        var native = new AssignedWallpaperDesktopManager();
        native.DevicePaths[0] = "mon";
        var service = new RecordingMonitorService(native);
        List<string> applied = ApplyAgedImages(service, native, WallpaperImageStore.RetainedImages);
        using IDisposable? held = obstacle == "lock" ? WallpaperImageStore.TryLock() : null;
        if (obstacle == "monitor") { native.Assigned = null; }
        service.SystemWallpaperReadable = obstacle != "system";

        // The oldest image is the first one a cleanup in another process would choose.
        using var reused = new MemoryStream(new byte[] { 0 });
        using var added = new MemoryStream(new byte[] { 200 });
        if (held == null) { service.SetWallpaper("mon", added); }
        service.SetWallpaper("mon", reused);

        Assert.IsTrue(applied.All(File.Exists));
        string reapplied = native.SetWallpaperCalls.Last().path;
        CollectionAssert.AreEqual(new byte[] { 0 }, File.ReadAllBytes(reapplied));
        Assert.AreEqual(obstacle != "lock", reapplied == applied[0], "Without the lock, an existing file may already be chosen for deletion.");
    }

    [TestMethod]
    /// <summary>
    /// Requests that failed must not push out images that were applied, and their files must not pile up.
    /// </summary>
    public void SetWallpaper_FromStream_FailedCallsDoNotUseRetainedSlots() {
        using var state = new TemporaryStateRoot();
        var native = new AssignedWallpaperDesktopManager();
        native.DevicePaths[0] = "mon";
        var service = new RecordingMonitorService(native);
        List<string> applied = ApplyAgedImages(service, native, WallpaperImageStore.RetainedImages);
        for (byte i = 100; i < 100 + WallpaperImageStore.RetainedImages; i++) {
            using var rejected = new MemoryStream(new[] { i });
            Assert.ThrowsExactly<ArgumentNullException>(() => service.SetWallpaper(string.Empty, rejected));
        }
        string[] unapplied = StoredImages().Except(applied, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.HasCount(WallpaperImageStore.RetainedImages, unapplied);
        File.SetCreationTimeUtc(unapplied[0], DateTime.UtcNow.AddHours(-2));

        using var again = new MemoryStream(new byte[] { WallpaperImageStore.RetainedImages - 1 });
        service.SetWallpaper("mon", again);

        Assert.IsTrue(applied.All(File.Exists), "Applied images keep their slots.");
        Assert.IsFalse(File.Exists(unapplied[0]), "An abandoned image must be removed.");
        Assert.IsTrue(unapplied.Skip(1).All(File.Exists), "A recent image may belong to a request that has not run yet.");
    }

    [TestMethod]
    [DoNotParallelize]
    /// <summary>
    /// Images waiting behind a slow request must survive the cleanup of every request that finishes first.
    /// </summary>
    public void SetWallpaper_FromStream_QueuedRequestsKeepTheirImages() {
        using var state = new TemporaryStateRoot();
        var native = new AssignedWallpaperDesktopManager();
        native.DevicePaths[0] = "mon";
        native.ReadableWhenApplied = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        var service = new RecordingMonitorService(native);
        using var release = new ManualResetEvent(false);
        using var blocked = new ManualResetEvent(false);
        int requests = WallpaperImageStore.RetainedImages + 5;
        Task blocker = Task.Run(() => WallpaperComApartment.Invoke(() => { blocked.Set(); return release.WaitOne(10000); }));
        Assert.IsTrue(blocked.WaitOne(5000));
        var callers = Enumerable.Range(0, requests).Select(i => new Thread(() => {
            using var image = new MemoryStream(new[] { (byte)i });
            service.SetWallpaper("mon", image);
        }) { IsBackground = true }).ToArray();
        Directory.CreateDirectory(WallpaperImageStore.DirectoryPath);
        try {
            foreach (Thread caller in callers) { caller.Start(); }
            Assert.IsTrue(SpinWait.SpinUntil(() => Directory.GetFiles(WallpaperImageStore.DirectoryPath).Length == requests, 5000),
                "Every request must have received its image before the first one runs.");
        } finally {
            release.Set();
        }

        Assert.IsTrue(callers.All(caller => caller.Join(10000)));
        blocker.GetAwaiter().GetResult();
        Assert.HasCount(requests, native.ReadableWhenApplied);
        Assert.IsTrue(native.ReadableWhenApplied.All(readable => readable));
        Assert.HasCount(WallpaperImageStore.RetainedImages, StoredImages());
    }

    private static string[] StoredImages() =>
        Directory.GetFiles(WallpaperImageStore.DirectoryPath).Where(path => Path.GetExtension(path) != ".lock").ToArray();

    private static List<string> ApplyAgedImages(MonitorService service, FakeDesktopManager native, int count) {
        var applied = new List<string>();
        DateTime start = DateTime.UtcNow.AddDays(-30);
        for (int i = 0; i < count; i++) {
            using var image = new MemoryStream(new[] { (byte)i });
            service.SetWallpaper("mon", image);
            applied.Add(native.SetWallpaperCalls.Last().path);
            File.SetLastWriteTimeUtc(applied[i], start.AddMinutes(i));
        }
        return applied;
    }

    private sealed class AssignedWallpaperDesktopManager : FakeDesktopManager, IDesktopManager {
        internal string? Assigned = string.Empty;
        internal System.Collections.Concurrent.ConcurrentQueue<bool>? ReadableWhenApplied;
        void IDesktopManager.SetWallpaper(string monitorId, string wallpaper) {
            ReadableWhenApplied?.Enqueue(File.Exists(wallpaper));
            SetWallpaper(monitorId, wallpaper);
        }
        string IDesktopManager.GetWallpaper(string monitorId) =>
            Assigned ?? throw new System.Runtime.InteropServices.COMException("The assignment cannot be read.");
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaper_StreamNull_Throws.
    /// </summary>
    public void SetWallpaper_StreamNull_Throws() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        Assert.ThrowsExactly<ArgumentNullException>(() => service.SetWallpaper("id", (Stream)null!));
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaper_FromUrl_InvalidSchemeThrows.
    /// </summary>
    public void SetWallpaper_FromUrl_InvalidSchemeThrows() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        string temp = Path.GetTempFileName();
        File.WriteAllBytes(temp, new byte[] {1});
        try {
            Assert.ThrowsExactly<NotSupportedException>(() => service.SetWallpaperFromUrl("m", new Uri(temp).AbsoluteUri));
        } finally {
            File.Delete(temp);
        }
    }

    [TestMethod]
    /// <summary>
    /// Test for GetWallpaper_ByIndex_ForwardsCall.
    /// </summary>
    public void GetWallpaper_ByIndex_ForwardsCall() {
        var fake = new FakeDesktopManager();
        fake.DevicePaths[0] = "d";
        var service = new MonitorService(fake);
        var res = service.GetWallpaper(0);
        Assert.AreEqual("wall", res);
        Assert.AreEqual("d", fake.GetWallpaperIds[0]);
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaperPosition_Forwards.
    /// </summary>
    public void SetWallpaperPosition_Forwards() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        service.SetWallpaperPosition(DesktopWallpaperPosition.Span);
        Assert.AreEqual(DesktopWallpaperPosition.Span, fake.WallpaperPosition);
    }

    [TestMethod]
    /// <summary>
    /// Test for GetWallpaperPosition_Forwards.
    /// </summary>
    public void GetWallpaperPosition_Forwards() {
        var fake = new FakeDesktopManager();
        fake.WallpaperPosition = DesktopWallpaperPosition.Tile;
        var service = new MonitorService(fake);
        Assert.AreEqual(DesktopWallpaperPosition.Tile, service.GetWallpaperPosition());
    }

    [TestMethod]
    /// <summary>
    /// Test for SetBackgroundColor_Forwards.
    /// </summary>
    public void SetBackgroundColor_Forwards() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        service.SetBackgroundColor(5);
        Assert.AreEqual((uint)5, fake.BackgroundColor);
    }

    [TestMethod]
    /// <summary>
    /// Test for GetBackgroundColor_Forwards.
    /// </summary>
    public void GetBackgroundColor_Forwards() {
        var fake = new FakeDesktopManager { BackgroundColor = 7 };
        var service = new MonitorService(fake);
        Assert.AreEqual((uint)7, service.GetBackgroundColor());
    }

    [TestMethod]
    /// <summary>
    /// Test for StopWallpaperSlideshow_CallsSetSlideshowWithZero.
    /// </summary>
    public void StopWallpaperSlideshow_CallsSetSlideshowWithZero() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        service.StopWallpaperSlideshow();
        Assert.AreEqual(IntPtr.Zero, fake.SetSlideshowCalls[0]);
    }

    [TestMethod]
    /// <summary>
    /// Test for AdvanceWallpaperSlide_ForwardsDirection.
    /// </summary>
    public void AdvanceWallpaperSlide_ForwardsDirection() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        service.AdvanceWallpaperSlide(DesktopSlideshowDirection.Backward);
        Assert.AreEqual(DesktopSlideshowDirection.Backward, fake.LastAdvanceDirection);
    }

    [TestMethod]
    /// <summary>
    /// Test for SetWallpaperSlideshowOptions_Forwards.
    /// </summary>
    public void SetWallpaperSlideshowOptions_Forwards() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);

        service.SetWallpaperSlideshowOptions(DesktopSlideshowOptions.ShuffleImages, 60000);

        Assert.AreEqual(DesktopSlideshowOptions.ShuffleImages, fake.SlideshowOptions);
        Assert.AreEqual((uint)60000, fake.SlideshowTick);
    }

    [TestMethod]
    /// <summary>
    /// Test for GetWallpaperSlideshow_ReturnsStateAndOptions.
    /// </summary>
    public void GetWallpaperSlideshow_ReturnsStateAndOptions() {
        var fake = new FakeDesktopManager {
            SlideshowOptions = DesktopSlideshowOptions.ShuffleImages,
            SlideshowTick = 300000,
            SlideshowState = DesktopSlideshowState.Enabled | DesktopSlideshowState.Slideshow
        };
        var service = new MonitorService(fake);

        var slideshow = service.GetWallpaperSlideshow();

        Assert.IsTrue(slideshow.IsEnabled);
        Assert.IsTrue(slideshow.IsRunning);
        Assert.IsTrue(slideshow.ShuffleImages);
        Assert.AreEqual((uint)300000, slideshow.SlideshowTick);
        Assert.AreEqual(0, slideshow.ImagePaths.Count);
    }

    [TestMethod]
    /// <summary>
    /// Test for StartWallpaperSlideshow_ThrowsOnNull.
    /// </summary>
    public void StartWallpaperSlideshow_ThrowsOnNull() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        Assert.ThrowsExactly<ArgumentNullException>(() => service.StartWallpaperSlideshow(null!));
    }

    [TestMethod]
    /// <summary>
    /// Test for GetMonitorDevicePathAt_Forwards.
    /// </summary>
    public void GetMonitorDevicePathAt_Forwards() {
        var fake = new FakeDesktopManager();
        fake.DevicePaths[0] = "xx";
        var service = new MonitorService(fake);
        Assert.AreEqual("xx", service.GetMonitorDevicePathAt(0));
    }

    [TestMethod]
    /// <summary>
    /// Test for GetMonitorBounds_Forwards.
    /// </summary>
    public void GetMonitorBounds_Forwards() {
        var fake = new FakeDesktopManager();
        var service = new MonitorService(fake);
        var rect = service.GetMonitorBounds("id");
        Assert.AreEqual(10, rect.Right);
    }
}
