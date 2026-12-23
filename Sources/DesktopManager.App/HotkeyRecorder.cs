using System.Runtime.InteropServices;
using DesktopManager.App.Core;
using Microsoft.UI.Dispatching;

namespace DesktopManager.App;

/// <summary>
/// Records one shortcut with a temporary keyboard hook. The hook sees keys before other hotkey tools, so an existing
/// shortcut can be recorded without running it. No key is stored or sent anywhere except the finished shortcut.
/// </summary>
internal sealed class HotkeyRecorder : IDisposable {
    private readonly HookProc _callback;
    private readonly HotkeyChordRecorder _chord;
    private readonly DispatcherQueue _queue;
    private IntPtr _hook;

    /// <summary>Raised on the UI thread when the prompt changes or recording ends.</summary>
    internal event Action<HotkeyChordRecorder>? Changed;

    internal HotkeyRecorder(DispatcherQueue queue) {
        _queue = queue;
        // The hook reports left and right modifiers, so leave out the keys that stand for either side (0x10 to 0x12).
        _chord = new HotkeyChordRecorder(Enumerable.Range(0x08, 0xF7).Where(key => key is < 0x10 or > 0x12 && GetAsyncKeyState(key) < 0)
            .Select(key => (VirtualKey)key).ToArray());
        _callback = OnKey;
        _hook = SetWindowsHookEx(13, _callback, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) {
            throw new System.ComponentModel.Win32Exception();
        }
    }

    private IntPtr OnKey(int code, IntPtr message, IntPtr data) {
        if (code < 0) {
            return CallNextHookEx(_hook, code, message, data);
        }
        var key = (VirtualKey)Marshal.ReadInt32(data);
        // WM_KEYUP and WM_SYSKEYUP are the odd message numbers.
        bool swallow = (message.ToInt64() & 1) != 0 ? _chord.KeyUp(key) : _chord.KeyDown(key);
        _queue.TryEnqueue(() => {
            if (_hook != IntPtr.Zero) {
                Changed?.Invoke(_chord);
            }
            if (_chord.IsFinished) {
                Dispose();
            }
        });
        return swallow ? new IntPtr(1) : CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose() {
        if (_hook != IntPtr.Zero) {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
