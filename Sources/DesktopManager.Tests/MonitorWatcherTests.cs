using System.Reflection;
using System.Runtime.InteropServices;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace DesktopManager.Tests;

[TestClass]
#if NET5_0_OR_GREATER
[SupportedOSPlatform("windows")]
#endif
/// <summary>
/// Test class for MonitorWatcherTests.
/// </summary>
public class MonitorWatcherTests {
    [TestMethod]
    /// <summary>
    /// Test for MonitorWatcher_CanBeCreated.
    /// </summary>
    public void MonitorWatcher_CanBeCreated() {
#if NET5_0_OR_GREATER
        if (!OperatingSystem.IsWindows()) {
#else
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
#endif
            Assert.Inconclusive("Test requires Windows");
        }

        using var watcher = new MonitorWatcher();
        Assert.IsNotNull(watcher);
    }

    [TestMethod]
    public void DisplayChangeWindow_ReceivesNotificationOnExistingWatcher() {
#if NET5_0_OR_GREATER
        if (!OperatingSystem.IsWindows()) {
#else
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
#endif
            Assert.Inconclusive("Test requires Windows");
        }

        using var observed = new System.Threading.ManualResetEventSlim();
        using var watcher = new MonitorWatcher();
        watcher.DisplaySettingsChanged += (_, _) => observed.Set();

        // Target only the watcher's own window. The desktop topology stays untouched.
        object window = typeof(MonitorWatcher).GetField("_deviceWindow", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(watcher)!;
        var handle = (IntPtr)window.GetType().GetField("_hwnd", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(window)!;
        bool topLevel = false;
        MonitorNativeMethods.EnumWindows((candidate, _) => {
            topLevel |= candidate == handle;
            return !topLevel;
        }, IntPtr.Zero);

        Assert.IsTrue(topLevel, "The watcher must own a top-level window to receive display broadcasts.");
        Assert.IsTrue(MonitorNativeMethods.PostMessage(handle, 0x007E, IntPtr.Zero, IntPtr.Zero));
        Assert.IsTrue(observed.Wait(TimeSpan.FromSeconds(5)), "The watcher did not deliver the display-change event.");
    }

    [TestMethod]
    /// <summary>
    /// Ensures finalizer does not throw after disposal.
    /// </summary>
    public void MonitorWatcher_FinalizerSafeAfterDispose() {
#if NET5_0_OR_GREATER
        if (!OperatingSystem.IsWindows()) {
#else
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
#endif
            Assert.Inconclusive("Test requires Windows");
        }

        MonitorWatcher? watcher = new MonitorWatcher();
        watcher.Dispose();
        watcher = null;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
