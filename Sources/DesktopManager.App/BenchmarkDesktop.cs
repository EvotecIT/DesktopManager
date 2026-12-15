using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DesktopManager.App;

internal sealed class BenchmarkCleanupException(string message) : Exception(message);

// A separate Win32 desktop, never switched to or shared with the user's windows.
// All discovery and actions run on the same thread attached to the isolated desktop.
internal static class BenchmarkDesktop {
    private const uint DesktopReadWriteCreate = 0x0001 | 0x0080 | 0x0002 | 0x0040;
    private const uint Popup = 0x80000000, Child = 0x40000000, Visible = 0x10000000;

    internal static Task Run(Action<nint, nint> measure, CancellationToken token) =>
        Run(_ => {
            var window = Create("STATIC", Popup | Visible, 0);
            try {
                var edit = Create("EDIT", Child | Visible, window);
                measure(window, edit);
            } finally {
                DestroyWindow(window);
            }
        }, token);

    internal static Task Run(Action<Guid> measure, CancellationToken token) => Task.Run(() => {
        nint desktop = 0;
        try {
            Exception? failure = null;
            var thread = new Thread(() => {
                try {
                    var id = Guid.NewGuid();
                    desktop = CreateDesktopW($"DesktopManager-{id:N}", 0, 0, 0, DesktopReadWriteCreate, 0);
                    if (desktop == 0) { throw new Win32Exception(); }
                    if (!SetThreadDesktop(desktop)) { throw new Win32Exception(); }
                    token.ThrowIfCancellationRequested();
                    WindowDpiContext.Execute(() => measure(id));
                } catch (Exception ex) {
                    failure = ex;
                }
            }) { IsBackground = true, Name = "DesktopManager benchmark" };
            thread.Start();
            thread.Join();
            if (failure is BenchmarkCleanupException cleanup) { throw cleanup; }
            token.ThrowIfCancellationRequested();
            if (failure != null) { throw new InvalidOperationException("The isolated benchmark failed.", failure); }
        } finally {
            if (desktop != 0 && !CloseDesktop(desktop)) { throw new Win32Exception(); }
        }
    }, token);

    private static nint Create(string name, uint style, nint parent) {
        // The placement service waits for restored windows to exceed 200 × 100 before moving.
        int width = parent == 0 ? 320 : 180;
        int height = parent == 0 ? 220 : 90;
        var handle = CreateWindowExW(0, name, "DesktopManager sample", style, 0, 0, width, height, parent, 0, 0, 0);
        return handle != 0 ? handle : throw new Win32Exception();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string name, string title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
}
