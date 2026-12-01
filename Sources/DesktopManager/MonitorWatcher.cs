#if !NETSTANDARD2_0 && !NETSTANDARD2_1
using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Collections.Generic;
using System.Threading;

namespace DesktopManager;

/// <summary>
/// Monitors display change notifications using <c>WM_DISPLAYCHANGE</c>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MonitorWatcher : IDisposable {
    /// <summary>
    /// Raised when display settings change.
    /// </summary>
    public event EventHandler? DisplaySettingsChanged;

    /// <summary>
    /// Raised when monitor orientation changes.
    /// </summary>
    public event EventHandler? OrientationChanged;

    /// <summary>
    /// Raised when monitor resolution changes.
    /// </summary>
    public event EventHandler? ResolutionChanged;

    /// <summary>
    /// Raised when monitor power is turned off.
    /// </summary>
    public event EventHandler? MonitorPoweredOff;

    /// <summary>
    /// Raised when monitor power is turned on.
    /// </summary>
    public event EventHandler? MonitorPoweredOn;

    /// <summary>
    /// Raised when a monitor is connected.
    /// </summary>
    public event EventHandler? MonitorConnected;

    /// <summary>
    /// Raised when a monitor is disconnected.
    /// </summary>
    public event EventHandler? MonitorDisconnected;

    private const int ENUM_CURRENT_SETTINGS = -1;

    private Dictionary<string, MonitorState> _state = new();
    internal Func<Dictionary<string, MonitorState>> StateProvider { get; set; }
    private int _disposed;
    private PowerBroadcastWindow? _powerWindow;
    private DeviceChangeWindow? _deviceWindow;

    private static readonly Guid GUID_MONITOR_POWER_ON = new("02731015-4510-4526-99E6-E5A17EBD1AEA");

    internal struct MonitorState {
        /// <summary>Current width of the monitor.</summary>
        public int Width;

        /// <summary>Current height of the monitor.</summary>
        public int Height;

        /// <summary>Current orientation of the monitor.</summary>
        public int Orientation;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MonitorWatcher"/> class.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">Thrown when not running on Windows.</exception>
    /// <exception cref="TimeoutException">A notification thread did not report readiness within five seconds.</exception>
    public MonitorWatcher() {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            throw new PlatformNotSupportedException("MonitorWatcher is supported only on Windows.");
        }

        StateProvider = GetCurrentStates;
        _state = StateProvider();
        try {
            _powerWindow = new PowerBroadcastWindow(this);
            _deviceWindow = new DeviceChangeWindow(this);
        } catch {
            _deviceWindow?.Dispose();
            _powerWindow?.Dispose();
            throw;
        }
    }

    internal void ProcessDisplaySettingsChanged() {
        Dictionary<string, MonitorState> current;
        try {
            current = StateProvider();
        } catch (Exception ex) {
            DesktopManagerDiagnostics.Report($"GetCurrentStates failed: {ex.Message}");
            return;
        }
        bool orientationChanged = false;
        bool resolutionChanged = false;

        foreach (var item in current) {
            if (_state.TryGetValue(item.Key, out var prev)) {
                if (prev.Orientation != item.Value.Orientation) {
                    orientationChanged = true;
                }
                if (prev.Width != item.Value.Width || prev.Height != item.Value.Height) {
                    resolutionChanged = true;
                }
            } else {
                orientationChanged = true;
                resolutionChanged = true;
            }
        }

        _state = current;

        Raise(DisplaySettingsChanged);
        if (orientationChanged) {
            Raise(OrientationChanged);
        }
        if (resolutionChanged) {
            Raise(ResolutionChanged);
        }
    }

    internal void ProcessPowerBroadcast(int state) {
        if (state == 0) {
            Raise(MonitorPoweredOff);
        } else {
            Raise(MonitorPoweredOn);
        }
    }

    internal void ProcessDeviceChange(IntPtr lParam, bool connected) {
        if (lParam == IntPtr.Zero) {
            return;
        }
        var hdr = Marshal.PtrToStructure<MonitorNativeMethods.DEV_BROADCAST_HDR>(lParam);
        if (hdr.dbch_devicetype == MonitorNativeMethods.DBT_DEVTYP_DEVICEINTERFACE) {
            var info = Marshal.PtrToStructure<MonitorNativeMethods.DEV_BROADCAST_DEVICEINTERFACE>(lParam);
            if (info.dbcc_classguid == MonitorNativeMethods.GUID_DEVINTERFACE_MONITOR) {
                if (connected) {
                    Raise(MonitorConnected);
                } else {
                    Raise(MonitorDisconnected);
                }
            }
        }
    }

    private void Raise(EventHandler? handlers) {
        if (handlers == null) {
            return;
        }
        foreach (EventHandler handler in handlers.GetInvocationList()) {
            if (Volatile.Read(ref _disposed) != 0) {
                return;
            }
            try {
                handler(this, EventArgs.Empty);
            } catch (Exception ex) {
                DesktopManagerDiagnostics.Report($"Monitor notification handler failed: {ex.Message}");
            }
        }
    }

    private Dictionary<string, MonitorState> GetCurrentStates() {
        Dictionary<string, MonitorState> states = new();
        uint index = 0;
        while (true) {
            DISPLAY_DEVICE device = new();
            device.cb = Marshal.SizeOf(device);
            if (!MonitorNativeMethods.EnumDisplayDevices(null, index, ref device, (uint)EnumDisplayDevicesFlags.EDD_GET_DEVICE_INTERFACE_NAME)) {
                break;
            }
            if ((device.StateFlags & DisplayDeviceStateFlags.AttachedToDesktop) != 0) {
                DEVMODE mode = new();
                mode.dmSize = (short)Marshal.SizeOf<DEVMODE>();
                if (MonitorNativeMethods.EnumDisplaySettings(device.DeviceName, ENUM_CURRENT_SETTINGS, ref mode)) {
                    states[device.DeviceName] = new MonitorState {
                        Width = mode.dmPelsWidth,
                        Height = mode.dmPelsHeight,
                        Orientation = mode.dmDisplayOrientation
                    };
                }
            }
            index++;
        }
        return states;
    }

    /// <summary>
    /// Unsubscribes from system events.
    /// </summary>
    public void Dispose() {
        Dispose(true);
    }

    /// <summary>
    /// Finalizes an instance of the <see cref="MonitorWatcher"/> class.
    /// </summary>
    ~MonitorWatcher() {
        Dispose(false);
    }

    private void Dispose(bool disposing) {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) {
            return;
        }

        if (disposing) {
            _powerWindow?.Dispose();
            _deviceWindow?.Dispose();
            GC.SuppressFinalize(this);
        }

    }

    private sealed class PowerBroadcastWindow : IDisposable {
        private readonly MonitorWatcher _parent;
        private IntPtr _hwnd;
        private IntPtr _notificationHandle;
        private Thread _thread;
        private MonitorNativeMethods.WndProc? _wndProc;
        private readonly ThreadStartup _ready = new();
        private Exception? _startupFailure;
        private volatile bool _stopping;

        public PowerBroadcastWindow(MonitorWatcher parent) {
            _parent = parent;
            _thread = new Thread(MessageLoop) { IsBackground = true };
            try {
                _ready.Start(_thread, "monitor power notification window");
            } catch {
                _stopping = true;
                var hwnd = _hwnd;
                if (hwnd != IntPtr.Zero) {
                    MonitorNativeMethods.PostMessage(hwnd, MonitorNativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                }
                throw;
            }
        }

        private void MessageLoop() {
            try {
                Start();
            } catch (Exception exception) {
                _startupFailure = exception;
                // A window left behind by a failed start would never be pumped or destroyed.
                if (_hwnd != IntPtr.Zero) {
                    MonitorNativeMethods.DestroyWindow(_hwnd);
                    _hwnd = IntPtr.Zero;
                }
                _ready.Signal(_startupFailure);
                return;
            }
            if (_hwnd == IntPtr.Zero) {
                return;
            }
            Pump();
        }

        private void Start() {
            _wndProc = WndProc;
            _hwnd = MonitorNativeMethods.CreateWindowExW(
                0,
                "Message",
                string.Empty,
                0,
                0,
                0,
                0,
                0,
                MonitorNativeMethods.HWND_MESSAGE,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) {
                _startupFailure = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                _ready.Signal(_startupFailure);
                return;
            }
            MonitorNativeMethods.SetWindowLongPtr(_hwnd, MonitorNativeMethods.GWLP_WNDPROC,
                Marshal.GetFunctionPointerForDelegate(_wndProc));
            var guid = GUID_MONITOR_POWER_ON;
            _notificationHandle = MonitorNativeMethods.RegisterPowerSettingNotification(
                _hwnd,
                ref guid,
                MonitorNativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
            if (_notificationHandle == IntPtr.Zero) {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Windows refused the monitor power notification.");
            }
            _ready.Signal();
        }

        private void Pump() {
            while (!_stopping) {
                if (!MonitorNativeMethods.PeekMessage(out MonitorNativeMethods.MSG msg, IntPtr.Zero, 0, 0, 1)) {
                    MonitorNativeMethods.MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 100, 0x04FF, 4);
                    continue;
                }
                if (msg.message == MonitorNativeMethods.WM_QUIT) {
                    break;
                }
                MonitorNativeMethods.TranslateMessage(ref msg);
                MonitorNativeMethods.DispatchMessage(ref msg);
            }

            if (_notificationHandle != IntPtr.Zero) {
                MonitorNativeMethods.UnregisterPowerSettingNotification(_notificationHandle);
                _notificationHandle = IntPtr.Zero;
            }
            if (_hwnd != IntPtr.Zero) {
                MonitorNativeMethods.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }

        private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == (uint)WindowMessage.WM_POWERBROADCAST && wParam.ToInt64() == MonitorNativeMethods.PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero) {
                var setting = Marshal.PtrToStructure<MonitorNativeMethods.POWERBROADCAST_SETTING>(lParam);
                if (setting.PowerSetting == GUID_MONITOR_POWER_ON) {
                    _parent.ProcessPowerBroadcast(setting.Data);
                }
            }
            return MonitorNativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        public void Dispose() {
            _stopping = true;
            var hwnd = _hwnd;
            if (hwnd != IntPtr.Zero) {
                MonitorNativeMethods.PostMessage(hwnd, MonitorNativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                if (Thread.CurrentThread != _thread && !_thread.Join(TimeSpan.FromSeconds(5))) {
                    DesktopManagerDiagnostics.Report("Monitor power notification shutdown is still pending.");
                }
            }
        }
    }

    private sealed class DeviceChangeWindow : IDisposable {
        private const uint DisplayChange = 0x007E;
        private const uint ProcessDisplayChange = 0x8000; // A private WM_APP message.
        private const int PopupStyle = unchecked((int)0x80000000);
        private readonly MonitorWatcher _parent;
        private IntPtr _hwnd;
        private IntPtr _notificationHandle;
        private Thread _thread;
        private MonitorNativeMethods.WndProc? _wndProc;
        private readonly ThreadStartup _ready = new();
        private Exception? _startupFailure;
        private volatile bool _stopping;

        public DeviceChangeWindow(MonitorWatcher parent) {
            _parent = parent;
            _thread = new Thread(MessageLoop) { IsBackground = true };
            try {
                _ready.Start(_thread, "monitor device notification window");
            } catch {
                _stopping = true;
                var hwnd = _hwnd;
                if (hwnd != IntPtr.Zero) {
                    MonitorNativeMethods.PostMessage(hwnd, MonitorNativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                }
                throw;
            }
        }

        private void MessageLoop() {
            try {
                Start();
            } catch (Exception exception) {
                _startupFailure = exception;
                // A window left behind by a failed start would never be pumped or destroyed.
                if (_hwnd != IntPtr.Zero) {
                    MonitorNativeMethods.DestroyWindow(_hwnd);
                    _hwnd = IntPtr.Zero;
                }
                _ready.Signal(_startupFailure);
                return;
            }
            if (_hwnd == IntPtr.Zero) {
                return;
            }
            Pump();
        }

        private void Start() {
            // Display changes are broadcast to top-level windows. Keep this window hidden.
            _wndProc = WndProc;
            _hwnd = MonitorNativeMethods.CreateWindowExW(
                0,
                "STATIC",
                string.Empty,
                PopupStyle,
                0,
                0,
                0,
                0,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);
            if (_hwnd == IntPtr.Zero) {
                _startupFailure = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                _ready.Signal(_startupFailure);
                return;
            }
            if (MonitorNativeMethods.SetWindowLongPtr(_hwnd, MonitorNativeMethods.GWLP_WNDPROC,
                    Marshal.GetFunctionPointerForDelegate(_wndProc)) == IntPtr.Zero) {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Could not install the display notification handler.");
            }
            MonitorNativeMethods.DEV_BROADCAST_DEVICEINTERFACE filter = new() {
                dbcc_size = (uint)Marshal.SizeOf<MonitorNativeMethods.DEV_BROADCAST_DEVICEINTERFACE>(),
                dbcc_devicetype = MonitorNativeMethods.DBT_DEVTYP_DEVICEINTERFACE,
                dbcc_classguid = MonitorNativeMethods.GUID_DEVINTERFACE_MONITOR
            };
            IntPtr pFilter = Marshal.AllocHGlobal(Marshal.SizeOf(filter));
            int registrationError;
            try {
                Marshal.StructureToPtr(filter, pFilter, false);
                _notificationHandle = MonitorNativeMethods.RegisterDeviceNotification(
                    _hwnd,
                    pFilter,
                    MonitorNativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
                registrationError = Marshal.GetLastWin32Error();
            } finally {
                Marshal.FreeHGlobal(pFilter);
            }
            if (_notificationHandle == IntPtr.Zero) {
                throw new System.ComponentModel.Win32Exception(registrationError, "Windows refused the monitor device notification.");
            }
            _ready.Signal();
        }

        private void Pump() {
            while (!_stopping) {
                if (!MonitorNativeMethods.PeekMessage(out MonitorNativeMethods.MSG msg, IntPtr.Zero, 0, 0, 1)) {
                    MonitorNativeMethods.MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 100, 0x04FF, 4);
                    continue;
                }
                if (msg.message == MonitorNativeMethods.WM_QUIT) {
                    break;
                }
                MonitorNativeMethods.TranslateMessage(ref msg);
                MonitorNativeMethods.DispatchMessage(ref msg);
            }

            if (_notificationHandle != IntPtr.Zero) {
                MonitorNativeMethods.UnregisterDeviceNotification(_notificationHandle);
                _notificationHandle = IntPtr.Zero;
            }
            if (_hwnd != IntPtr.Zero) {
                MonitorNativeMethods.DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
        }

        private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == DisplayChange) {
                // A monitor query or subscriber must not hold up the system broadcast.
                if (!MonitorNativeMethods.PostMessage(hWnd, ProcessDisplayChange, IntPtr.Zero, IntPtr.Zero)) {
                    DesktopManagerDiagnostics.Report("Could not queue the display change notification.");
                }
                return IntPtr.Zero;
            }
            if (msg == ProcessDisplayChange) {
                _parent.ProcessDisplaySettingsChanged();
                return IntPtr.Zero;
            }
            if (msg == (uint)WindowMessage.WM_DEVICECHANGE) {
                if (wParam.ToInt64() == MonitorNativeMethods.DBT_DEVICEARRIVAL) {
                    _parent.ProcessDeviceChange(lParam, true);
                } else if (wParam.ToInt64() == MonitorNativeMethods.DBT_DEVICEREMOVECOMPLETE) {
                    _parent.ProcessDeviceChange(lParam, false);
                }
            }
            return MonitorNativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        public void Dispose() {
            _stopping = true;
            var hwnd = _hwnd;
            if (hwnd != IntPtr.Zero) {
                MonitorNativeMethods.PostMessage(hwnd, MonitorNativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                if (Thread.CurrentThread != _thread && !_thread.Join(TimeSpan.FromSeconds(5))) {
                    DesktopManagerDiagnostics.Report("Monitor device notification shutdown is still pending.");
                }
            }
        }
    }
}


#endif
