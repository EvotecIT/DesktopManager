using System.Linq;
using System.Runtime.InteropServices;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests for verifying window titles are retrieved without truncation.
/// </summary>
public class WindowTitleLengthTests {
    [TestMethod]
    /// <summary>
    /// Ensures GetWindows returns complete window titles.
    /// </summary>
    public void GetWindows_TitleIsNotTruncated() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }

        var manager = new WindowManager();
        var windows = manager.GetWindows();
        if (windows.Count == 0) {
            Assert.Inconclusive("No windows found to test");
        }

        var window = windows.First();
        int expectedLength = MonitorNativeMethods.GetWindowTextLength(window.Handle);
        Assert.AreEqual(expectedLength, window.Title.Length);
    }

    [TestMethod]
    /// <summary>
    /// Ensures titles keep characters that the Windows code page does not have.
    /// </summary>
    public void GetWindowText_KeepsUnicodeCharacters() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            Assert.Inconclusive("Test requires Windows");
        }

        const string title = "Za\u017C\u00F3\u0142\u0107 \u65E5\u672C \U0001F389 Microsoft\u200B Edge";
        // The window stays hidden.
        IntPtr handle = MonitorNativeMethods.CreateWindowExW(0, "STATIC", title, 0, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        Assert.AreNotEqual(IntPtr.Zero, handle);
        try {
            Assert.AreEqual(title, WindowTextHelper.GetWindowText(handle));
        } finally {
            MonitorNativeMethods.DestroyWindow(handle);
        }
    }
}
