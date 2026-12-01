#if NET8_0_OR_GREATER && WINDOWS
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopManager;

// Keeps the artwork lazy and lets MediaSessionService apply its existing read limit.
internal sealed class WinRtArtworkStream : Stream {
    private readonly object _gate = new();
    private readonly WinRtAbi.Reference _stream;
    private readonly WinRtAbi.MtaLease _lease;
    private bool _disposed;

    private WinRtArtworkStream(WinRtAbi.Reference stream, WinRtAbi.MtaLease lease) {
        _stream = stream;
        _lease = lease;
    }

    internal static WinRtArtworkStream Open(IntPtr randomAccess) {
        var lease = new WinRtAbi.MtaLease();
        try {
            return new WinRtArtworkStream(WinRtAbi.OpenReadStream(randomAccess), lease);
        } catch {
            lease.Dispose();
            throw;
        }
    }

    public override bool CanRead => !_disposed;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        WorkerInvocation<int>.WaitFor(ReadAsync(buffer, offset, count, CancellationToken.None), "Media artwork read");

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
        ValidateBufferArguments(buffer, offset, count);
        return WinRtAbi.RunAsync(() => {
            lock (_gate) {
                ObjectDisposedException.ThrowIf(_disposed, this);
                cancellationToken.ThrowIfCancellationRequested();
                if (count == 0) {
                    return 0;
                }

                var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try {
                    IntPtr address = IntPtr.Add(pin.AddrOfPinnedObject(), offset);
                    WinRtAbi.Check(WinRtAbi.Method<ReadNative>(_stream.Pointer, 3)(
                        _stream.Pointer, address, (uint)count, out uint bytesRead));
                    return checked((int)bytesRead);
                } finally {
                    pin.Free();
                }
            }
        });
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            WorkerInvocation<bool>.WaitFor(WinRtAbi.RunAsync(() => {
                lock (_gate) {
                    if (!_disposed) {
                        _disposed = true;
                        _stream.Dispose();
                        _lease.Dispose();
                    }
                }
                return true;
            }), "Media artwork disposal");
        }
        base.Dispose(disposing);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadNative(IntPtr self, IntPtr buffer, uint count, out uint bytesRead);

}
#endif
