using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DesktopManager.HotkeyHost;

// This mode runs before hotkey registration. Only join an existing private benchmark desktop.
// The redirected input pipe closes if the parent exits unexpectedly.
internal static class BenchmarkWindow {
    internal static int Serve(Guid id, string role) {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) { return 1; }
        var desktop = OpenDesktopW($"DesktopManager-{id:N}", 0, false, 0xC3);
        if (desktop == 0 || !SetThreadDesktop(desktop)) { throw new Win32Exception(); }
        // The desktop stays attached until this short-lived process exits.
        if (SetThreadDpiAwarenessContext(-3) == 0) { throw new Win32Exception(); }
        var window = CreateWindowExW(0, "STATIC", role, 0x90000000, 0, 0, 320, 220, 0, 0, 0, 0);
        if (window == 0) { throw new Win32Exception(); }
        try {
            var edit = CreateWindowExW(0, "EDIT", role == "Source" ? "Gdańsk" : "London", 0x50000080,
                0, 0, 260, 70, window, 0, 0, 0);
            if (edit == 0) { throw new Win32Exception(); }
            var owner = GetCurrentThreadId();
            new Thread(() => {
                try { Console.ReadLine(); }
                finally { PostThreadMessageW(owner, 0x0012, 0, 0); }
            }) { IsBackground = true }.Start();
            Console.WriteLine($"{window} {edit}");
            while (GetMessageW(out var message, 0, 0, 0) > 0) {
                DispatchMessageW(ref message);
            }
            return 0;
        } finally {
            DestroyWindow(window);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message {
        public nint Window;
        public uint Id;
        public nuint Word;
        public nint Param;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenDesktopW(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string name, string title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    private static extern bool PostThreadMessageW(uint thread, uint message, nuint word, nint param);
    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref Message message);
}
