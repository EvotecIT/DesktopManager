using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DesktopManager.App;

// Only the two built-in, single-process utilities below. Keep the original process
// handle for cancellation so that a recycled PID cannot target another app.
internal sealed class BenchmarkUtility : IDisposable {
    private readonly nint _handle;
    private readonly CancellationTokenRegistration _stop;
    internal int Id { get; }
    internal bool Exited => WaitForSingleObject(_handle, 0) != 258;

    internal BenchmarkUtility(Guid desktop, bool characterMap, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var startup = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = $"WinSta0\\DesktopManager-{desktop:N}" };
        string directory = Environment.SystemDirectory;
        string file = Path.Combine(directory, characterMap ? "charmap.exe" : "winver.exe");
        if (!CreateProcessW(file, 0, 0, 0, false, 0, 0, directory, ref startup, out var process)) {
            throw new Win32Exception();
        }
        CloseHandle(process.Thread);
        _handle = process.Process;
        Id = process.Id;
        _stop = token.Register(Interrupt);
        WaitForInputIdle(_handle, 3000);
    }

    private void Interrupt() => TerminateProcess(_handle, 0);

    public void Dispose() {
        _stop.Dispose();
        try {
            if (!Exited) { Interrupt(); }
            if (WaitForSingleObject(_handle, 5000) != 0) {
                throw new BenchmarkCleanupException("A benchmark utility did not exit. Check Diagnostics before retrying.");
            }
        } finally {
            CloseHandle(_handle);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup {
        internal int Size;
        internal nint Reserved;
        internal string Desktop;
        internal nint Title;
        internal int X, Y, Width, Height, Columns, Rows, Attributes, Flags;
        internal short Show, Count;
        internal nint Bytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation {
        internal nint Process, Thread;
        internal int Id, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string file, nint command, nint processSecurity, nint threadSecurity,
        bool inherit, uint flags, nint environment, string directory, ref Startup startup, out ProcessInformation info);
    [DllImport("user32.dll")]
    private static extern uint WaitForInputIdle(nint process, uint timeout);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint timeout);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
