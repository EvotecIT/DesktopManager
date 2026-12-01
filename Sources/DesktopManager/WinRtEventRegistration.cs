#if NET8_0_OR_GREATER
using System.Runtime.InteropServices.Marshalling;

namespace DesktopManager;

// A WinRT TypedEventHandler implements IUnknown and invokes one HRESULT method.
// WinRT owns its own reference after add; this registration also retains the callback
// while the containing service controls whether queued callbacks can still be delivered.
internal sealed unsafe class WinRtEventRegistration : IDisposable {
    private readonly IntPtr _source;
    private readonly int _removeSlot;
    private readonly long _token;
    private readonly WinRtAbi.Reference _callback;
    private bool _disposed;

    private WinRtEventRegistration(IntPtr source, int removeSlot, long token, WinRtAbi.Reference callback) {
        _source = source;
        _removeSlot = removeSlot;
        _token = token;
        _callback = callback;
    }

    internal static WinRtEventRegistration Add<T>(IntPtr source, int addSlot, int removeSlot, T handler)
        where T : class {
        var callback = new WinRtAbi.Reference((IntPtr)ComInterfaceMarshaller<T>.ConvertToUnmanaged(handler));
        try {
            WinRtAbi.Check(WinRtAbi.Method<AddHandler>(source, addSlot)(source, callback.Pointer, out long token));
            return new WinRtEventRegistration(source, removeSlot, token, callback);
        } catch {
            callback.Dispose();
            throw;
        }
    }

    public void Dispose() {
        if (_disposed) {
            return;
        }
        _disposed = true;
        try {
            WinRtAbi.Check(WinRtAbi.Method<RemoveHandler>(_source, _removeSlot)(_source, _token));
        } catch (Exception ex) {
            DesktopManagerDiagnostics.Report($"A WinRT event subscription could not be removed: {ex.Message}");
        } finally {
            _callback.Dispose();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int AddHandler(IntPtr self, IntPtr callback, out long token);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RemoveHandler(IntPtr self, long token);
}
#endif
