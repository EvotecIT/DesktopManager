using System.Runtime.InteropServices;

namespace DesktopManager.Cli;

/// <summary>Returns the foreground to the user's window when the app being used takes it.</summary>
internal sealed class FocusKeeper : IDisposable {
    private const uint Previous = 3; // GW_HWNDPREV
    private const uint Owner = 4; // GW_OWNER
    private const int Tail = 250; // Browsers can come forward shortly after the call has returned.
    private const int Longest = 60000; // An app that never finishes must not keep the watch running.

    private readonly IntPtr _target;
    private readonly Func<bool> _busy;
    private IntPtr _user;
    private readonly uint _input;
    private readonly IntPtr _above;
    private readonly Thread? _watch;
    private volatile bool _finished;

    internal int HandedBack { get; private set; }
    internal long LongestMilliseconds { get; private set; }

    /// <param name="busy">True while an app that did not answer in time may still carry out the step.</param>
    internal FocusKeeper(IntPtr target, Func<bool> busy) {
        _target = target;
        _busy = busy;
        _user = MonitorNativeMethods.GetForegroundWindow();
        ForegroundInteraction.TryStart(out _input);
        if (_user == IntPtr.Zero || _user == target) {
            return;
        }
        _above = MonitorNativeMethods.GetWindow(target, Previous);
        _watch = new Thread(Watch) { IsBackground = true, Name = "DesktopManager focus" };
        _watch.Start();
    }

    // The user may choose this window themselves with a click on it or the taskbar, Alt+Tab or the Windows key.
    private bool UserIsSwitching() {
        foreach (int key in new[] { 0x12, 0x5B, 0x5C }) {
            if (Down(key)) {
                return true;
            }
        }
        if (!Down(0x01) || !MonitorNativeMethods.GetCursorPos(out var point)) {
            return false;
        }
        IntPtr under = MonitorNativeMethods.GetAncestor(WindowFromPoint(point), MonitorNativeMethods.GA_ROOT);
        return under == _target || under == FindWindow("Shell_TrayWnd", null);
    }

    private static bool Down(int key) => (MonitorNativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(MonitorNativeMethods.POINT point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? title);

    private void Watch() {
        var tail = new System.Diagnostics.Stopwatch();
        var late = new System.Diagnostics.Stopwatch();
        while (!_finished || tail.ElapsedMilliseconds < Tail) {
            if (_finished) {
                late.Start();
                if (!_busy() || late.ElapsedMilliseconds > Longest) {
                    tail.Start();
                }
            }
            if (UserIsSwitching()) {
                return;
            }
            IntPtr front = MonitorNativeMethods.GetForegroundWindow();
            if (front == _target) {
                if (!GiveBack(front)) {
                    return;
                }
            } else if (front != IntPtr.Zero && front != _user) {
                if (ChosenByUser(front)) {
                    _user = front;
                } else if (OwnedByTarget(front) && !GiveBack(front)) {
                    return; // A dialog the step opened stays open behind the user's window.
                }
            }
            Thread.Sleep(5);
        }
    }

    // Windows also come forward on their own. One counts as chosen only after some input, and a window
    // of the app being used only while the mouse button is down.
    private bool ChosenByUser(IntPtr window) {
        MonitorNativeMethods.GetWindowThreadProcessId(window, out uint process);
        MonitorNativeMethods.GetWindowThreadProcessId(_target, out uint own);
        return Down(0x01) || (process != own && ForegroundInteraction.TryStart(out uint latest) && latest != _input);
    }

    private bool OwnedByTarget(IntPtr window) {
        for (int depth = 0; window != IntPtr.Zero && depth < 16; depth++) {
            window = MonitorNativeMethods.GetWindow(window, Owner);
            if (window == _target) {
                return true;
            }
        }
        return false;
    }

    /// <summary>Returns false when the user chose the window that is in front.</summary>
    private bool GiveBack(IntPtr taken) {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 1000 && MonitorNativeMethods.IsWindowVisible(_user)) {
            if (UserIsSwitching()) {
                return false;
            }
            if (MonitorNativeMethods.GetForegroundWindow() != taken) {
                return true; // Another window came forward in the meantime. The watch decides about that one.
            }
            uint own = MonitorNativeMethods.GetCurrentThreadId();
            uint owner = MonitorNativeMethods.GetWindowThreadProcessId(taken, out _);
            // Windows lets only the foreground thread pass focus on. Setting the window, and not a control in it,
            // keeps the caret where the user left it.
            bool attached = MonitorNativeMethods.AttachThreadInput(own, owner, true);
            try {
                MonitorNativeMethods.SetForegroundWindow(_user);
            } finally {
                if (attached) {
                    MonitorNativeMethods.AttachThreadInput(own, owner, false);
                }
            }
            if (MonitorNativeMethods.GetForegroundWindow() != taken) {
                if (taken == _target && _above != IntPtr.Zero && MonitorNativeMethods.IsWindowVisible(_above)) {
                    MonitorNativeMethods.SetWindowPos(_target, _above, 0, 0, 0, 0, MonitorNativeMethods.SWP_NOSIZE |
                        MonitorNativeMethods.SWP_NOACTIVATE | 0x0002);
                }
                HandedBack++;
                LongestMilliseconds = Math.Max(LongestMilliseconds, clock.ElapsedMilliseconds);
                return true;
            }
            Thread.Sleep(5);
        }
        return true;
    }

    public void Dispose() {
        _finished = true;
        if (!_busy()) {
            _watch?.Join();
        }
    }
}
