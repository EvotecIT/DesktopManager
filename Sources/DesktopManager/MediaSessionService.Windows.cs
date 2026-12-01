#if NET8_0_OR_GREATER && WINDOWS
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopManager;

[SupportedOSPlatform("windows10.0.17763.0")]
internal sealed class MediaSessionServiceWindowsBackend : IMediaSessionBackend {
    private readonly object _sync = new();
    private readonly WinRtAbi.MtaLease _lease;
    private readonly WinRtAbi.Reference _manager;
    private WinRtEventRegistration? _managerSubscription;
    private ObservedMediaSession? _session;
    private long _version;
    private volatile bool _disposed;

    private MediaSessionServiceWindowsBackend(WinRtAbi.Reference manager, WinRtAbi.MtaLease lease) {
        _manager = manager;
        _lease = lease;
    }

    internal static Task<IMediaSessionBackend?> CreateAsync() => WinRtAbi.RunAsync<IMediaSessionBackend?>(() => {
        var lease = new WinRtAbi.MtaLease();
        MediaSessionServiceWindowsBackend? backend = null;
        try {
            backend = new MediaSessionServiceWindowsBackend(MediaWinRt.OpenManager(), lease);
            lock (backend._sync) {
                backend._managerSubscription = MediaWinRt.ObserveManager(backend._manager.Pointer,
                    () => backend.QueueNativeChange(null));
                backend.RefreshSession();
            }
            return backend;
        } catch {
            if (backend == null) {
                lease.Dispose();
            } else {
                lock (backend._sync) {
                    backend.DisposeNative();
                }
            }
            throw;
        }
    });

    public event EventHandler? Changed;

    public long Version => Interlocked.Read(ref _version);

    public Task<MediaSessionServiceData?> GetCurrentAsync() => WinRtAbi.RunAsync<MediaSessionServiceData?>(() => {
        WinRtAbi.Reference session;
        long version;
        lock (_sync) {
            ThrowIfDisposed();
            RefreshSession();
            if (_session == null) {
                return null;
            }
            session = _session.Retain();
            version = Version;
        }

        using (session) {
            using var properties = MediaWinRt.ReadProperties(session.Pointer);
            MediaSessionServiceData data;
            lock (_sync) {
                ThrowIfDisposed();
                if (version != Version) {
                    throw new InvalidOperationException("The media session changed during the read; refresh again.");
                }
                data = MediaWinRt.ReadData(session.Pointer, properties.Pointer, version);
            }
            data.Artwork = MediaWinRt.TryOpenArtwork(properties.Pointer);
            return data;
        }
    });

    public Task<bool?> SendAsync(MediaSessionServiceCommand command, Func<Action, bool> tryDispatch) => WinRtAbi.RunAsync<bool?>(() => {
        WinRtAbi.Reference? operation = null;
        lock (_sync) {
            ThrowIfDisposed();
            RefreshSession();
            var session = _session;
            if (session == null) {
                return null;
            }

            // Hold the selected session stable, then order native dispatch against public disposal.
            tryDispatch(() => operation = MediaWinRt.StartCommand(session.Pointer, command));
        }
        using (operation) {
            return operation == null ? null : MediaWinRt.ReadCommandResult(operation.Pointer);
        }
    });

    private void RefreshSession() {
        using var current = MediaWinRt.GetCurrentSession(_manager.Pointer);
        if (MediaWinRt.IsSameSession(current.Pointer, _session?.Pointer ?? IntPtr.Zero)) {
            return;
        }

        var previous = _session;
        _session = null;
        previous?.Dispose();
        Interlocked.Increment(ref _version);
        if (!current.IsNull) {
            _session = new ObservedMediaSession(this, current);
        }
    }

    // Do not call back into Windows or take the service lock on the native event thread:
    // unregistering an event can wait for an in-flight callback.
    private void QueueNativeChange(ObservedMediaSession? sender) {
        if (_disposed || (sender != null && !sender.IsActive)) {
            return;
        }

        // Invalidate pending metadata reads before the queued refresh or notification runs.
        Interlocked.Increment(ref _version);
        _ = OnNativeChangeAsync(sender);
    }

    private async Task OnNativeChangeAsync(ObservedMediaSession? sender) {
        try {
            bool changed = await WinRtAbi.RunAsync(() => {
                lock (_sync) {
                    if (_disposed || (sender != null && !ReferenceEquals(sender, _session))) {
                        return false;
                    }
                    if (sender == null) {
                        RefreshSession();
                    }
                    return true;
                }
            }).ConfigureAwait(false);
            if (changed) {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        } catch (Exception ex) {
            DesktopManagerDiagnostics.Report($"Media session notification failed: {ex.Message}");
        }
    }

    private void ThrowIfDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(MediaSessionService));
        }
    }

    private void DisposeNative() {
        if (_disposed) {
            return;
        }
        _disposed = true;
        Interlocked.Increment(ref _version);
        Changed = null;
        _managerSubscription?.Dispose();
        _session?.Dispose();
        _session = null;
        _manager.Dispose();
        _lease.Dispose();
    }

    public void Dispose() => WorkerInvocation<bool>.WaitFor(WinRtAbi.RunAsync(() => {
        lock (_sync) {
            DisposeNative();
        }
        return true;
    }), "Media session disposal");

    private sealed class ObservedMediaSession : IDisposable {
        private readonly WinRtAbi.Reference _reference;
        private readonly WinRtEventRegistration[] _subscriptions;
        private volatile bool _active = true;

        internal ObservedMediaSession(MediaSessionServiceWindowsBackend owner, WinRtAbi.Reference session) {
            _reference = session.Retain();
            try {
                _subscriptions = MediaWinRt.ObserveSession(_reference.Pointer, () => owner.QueueNativeChange(this));
            } catch {
                _active = false;
                _reference.Dispose();
                throw;
            }
        }

        internal IntPtr Pointer => _reference.Pointer;
        internal bool IsActive => _active;
        internal WinRtAbi.Reference Retain() => _reference.Retain();

        public void Dispose() {
            _active = false;
            foreach (var subscription in _subscriptions) {
                subscription.Dispose();
            }
            _reference.Dispose();
        }
    }
}
#endif
