using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Test class for MonitorServiceCleanupTests.
/// </summary>
public class MonitorServiceCleanupTests {
    private class ThrowingWallpaperDesktopManager : IDesktopManager {
        /// <summary>Image path the rejected call received.</summary>
        public string? AttemptedPath;
        /// <summary>
        /// Test for SetWallpaper.
        /// </summary>
        public void SetWallpaper(string monitorId, string wallpaper) {
            AttemptedPath = wallpaper;
            throw new COMException();
        }
        /// <summary>
        /// Test for GetWallpaper.
        /// </summary>
        public string GetWallpaper(string monitorId) => "wall";
        /// <summary>
        /// Test for GetMonitorDevicePathAt.
        /// </summary>
        public string GetMonitorDevicePathAt(uint monitorIndex) => "id";
        /// <summary>
        /// Test for GetMonitorDevicePathCount.
        /// </summary>
        public uint GetMonitorDevicePathCount() => 1;
        /// <summary>
        /// Test for GetMonitorBounds.
        /// </summary>
        public RECT GetMonitorBounds(string monitorId) => new() { Right = 100, Bottom = 100 };
        /// <summary>
        /// Test for SetBackgroundColor.
        /// </summary>
        public void SetBackgroundColor(uint color) { }
        /// <summary>
        /// Test for GetBackgroundColor.
        /// </summary>
        public uint GetBackgroundColor() => 0;
        /// <summary>
        /// Test for SetPosition.
        /// </summary>
        public void SetPosition(DesktopWallpaperPosition position) { }
        /// <summary>
        /// Test for GetPosition.
        /// </summary>
        public DesktopWallpaperPosition GetPosition() => DesktopWallpaperPosition.Center;
        /// <summary>
        /// Test for SetSlideshow.
        /// </summary>
        public void SetSlideshow(IntPtr items) { }
        /// <summary>
        /// Test for GetSlideshow.
        /// </summary>
        public uint GetSlideshow(out IntPtr items) { items = IntPtr.Zero; return 0; }
        /// <summary>
        /// Test for SetSlideshowOptions.
        /// </summary>
        public void SetSlideshowOptions(DesktopSlideshowOptions options, uint slideshowTick) { }
        /// <summary>
        /// Test for GetSlideshowOptions.
        /// </summary>
        public uint GetSlideshowOptions(out DesktopSlideshowOptions options, out uint slideshowTick) { options = DesktopSlideshowOptions.None; slideshowTick = 0; return 0; }
        /// <summary>
        /// Test for AdvanceSlideshow.
        /// </summary>
        public void AdvanceSlideshow(string? monitorId, DesktopSlideshowDirection direction) { }
        /// <summary>
        /// Test for GetStatus.
        /// </summary>
        public uint GetStatus(out DesktopSlideshowState state) { state = DesktopSlideshowState.Enabled; return 0; }
        /// <summary>
        /// Test for Enable.
        /// </summary>
        public void Enable(bool enable) { }
    }

    private class ThrowingStream : Stream {
        /// <inheritdoc />
        public override bool CanRead => true;

        /// <inheritdoc />
        public override bool CanSeek => false;

        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override long Length => 0;

        /// <inheritdoc />
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        /// <summary>
        /// Test for Flush.
        /// </summary>
        public override void Flush() { }
        /// <summary>
        /// Test for Read.
        /// </summary>
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException();
        /// <summary>
        /// Test for Seek.
        /// </summary>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        /// <summary>
        /// Test for SetLength.
        /// </summary>
        public override void SetLength(long value) => throw new NotSupportedException();
        /// <summary>
        /// Test for Write.
        /// </summary>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    /// <summary>
    /// The session-wide fallback stores the same path, so its image must outlive the call too.
    /// </summary>
    public void SetWallpaper_FromStream_NativeFailure_KeepsImageForSystemFallback(bool allMonitors) {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }
        using var state = new TemporaryStateRoot();
        var fake = new ThrowingWallpaperDesktopManager();
        var service = new RecordingMonitorService(fake);
        using var ms = new MemoryStream(new byte[] { 1, 2, 3 });
        if (allMonitors) {
            service.SetWallpaper(ms);
        } else {
            service.SetWallpaper("mon", ms);
        }
        CollectionAssert.AreEqual(new[] { fake.AttemptedPath }, service.SystemWallpaperPaths);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(fake.AttemptedPath!));
    }

    [TestMethod]
    /// <summary>
    /// A source that fails while it is read must not leave a partial image behind.
    /// </summary>
    public void SetWallpaper_FromStream_ReadFailure_LeavesNoFile() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }
        using var state = new TemporaryStateRoot();
        var service = new RecordingMonitorService(new FakeDesktopManager());
        using var stream = new ThrowingStream();
        Assert.ThrowsExactly<IOException>(() => service.SetWallpaper("mon", stream));
        Assert.IsEmpty(Directory.GetFiles(WallpaperImageStore.DirectoryPath));
    }
}
