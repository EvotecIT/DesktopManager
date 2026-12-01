#if NET8_0_OR_GREATER
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopManager;

/// <summary>Enumerates, controls, and observes individual radios through the Windows radio API.</summary>
[SupportedOSPlatform("windows10.0.14393.0")]
public sealed partial class RadioService : IDisposable {
    private static readonly Guid StaticsId = new("5fb6a12e-67cb-46ae-aae9-65919f86eff4");
    private static readonly Guid AccessOperationId = new("21fb30ef-072f-502c-9898-d0c3b2cd9ac5");
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StateVerificationTimeout = TimeSpan.FromSeconds(5);
    private readonly object _monitorGate = new();
    private readonly List<RadioObservation> _observations = new();
    private WinRtAbi.MtaLease? _observationLease;
    private long _monitorRequest;
    private long _observationRequest;
    private volatile bool _disposed;

    /// <summary>Gets a current snapshot of all radios exposed to this process.</summary>
    /// <param name="cancellationToken">A token for canceling enumeration.</param>
    /// <returns>The current radio snapshots.</returns>
    public async Task<IReadOnlyList<DesktopRadioInfo>> GetRadiosAsync(CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        return await WinRtAbi.RunAsync<IReadOnlyList<DesktopRadioInfo>>(() => {
            using var radios = GetRadios(cancellationToken);
            int count = WinRtAbi.Count(radios.Pointer);
            var results = new DesktopRadioInfo[count];
            for (int index = 0; index < count; index++) {
                using var radio = WinRtAbi.At(radios.Pointer, (uint)index);
                results[index] = ReadRadio(radio.Pointer);
            }
            return results;
        }).ConfigureAwait(false);
    }

    /// <summary>Applies an explicit state to radios matching a kind and optional Windows-provided name.</summary>
    /// <param name="kind">The radio technology to select.</param>
    /// <param name="state">The explicit On or Off state to request.</param>
    /// <param name="name">An optional exact radio name, compared case-insensitively. Omit to select every radio of the requested kind.</param>
    /// <param name="cancellationToken">A token checked between Windows operations and during state verification.</param>
    /// <returns>One result for each matching radio.</returns>
    public async Task<IReadOnlyList<DesktopRadioSetResult>> SetRadioStateAsync(DesktopRadioKind kind,
        DesktopRadioState state, string? name = null, CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        if (state != DesktopRadioState.On && state != DesktopRadioState.Off) {
            throw new ArgumentOutOfRangeException(nameof(state), state, "Only On and Off can be requested.");
        }

        // Retain the selected devices during consent. A device arriving during the prompt
        // must not silently become part of the mutation.
        var selection = await WinRtAbi.RunAsync(() => SelectRadios(kind, name, cancellationToken));
        try {
            cancellationToken.ThrowIfCancellationRequested();
            // The first permission request can show consent UI. Start it on the calling
            // context and let the user finish before checking for cancellation again.
            int access = await WinRtAbi.CompleteOnMta(RequestAccess, AccessOperationId,
                operation => WinRtAbi.GetInt32(operation, 8), "radio access")
                .ConfigureAwait(false);
            return await WinRtAbi.RunAsync<IReadOnlyList<DesktopRadioSetResult>>(() => {
                var results = new DesktopRadioSetResult[selection.Radios.Count];
                for (int index = 0; index < results.Length; index++) {
                    cancellationToken.ThrowIfCancellationRequested();
                    results[index] = SetState(selection.Radios[index].Pointer, access, state, cancellationToken);
                }
                return results;
            }).ConfigureAwait(false);
        } finally {
            await WinRtAbi.RunAsync(() => {
                selection.Dispose();
                return true;
            }).ConfigureAwait(false);
        }
    }

    /// <summary>Starts observing the radios currently exposed to this process. Call again to refresh subscriptions after device changes.</summary>
    /// <param name="cancellationToken">A token for canceling enumeration and registration.</param>
    public async Task StartMonitoringAsync(CancellationToken cancellationToken = default) {
        ThrowIfDisposed();
        long request = Interlocked.Increment(ref _monitorRequest);
        await WinRtAbi.RunAsync(() => {
            lock (_monitorGate) {
                ThrowIfDisposed();
                if (request != Interlocked.Read(ref _monitorRequest)) {
                    return true;
                }
                ReleaseObservations();
            }

            // Enumeration can wait for Windows. Let stop and dispose retire observations while it runs.
            using var radios = GetRadios(cancellationToken);
            lock (_monitorGate) {
                ThrowIfDisposed();
                if (request != Interlocked.Read(ref _monitorRequest)) {
                    return true;
                }
                cancellationToken.ThrowIfCancellationRequested();
                _observationLease = new WinRtAbi.MtaLease();
                _observationRequest = request;
                try {
                    int count = WinRtAbi.Count(radios.Pointer);
                    for (int index = 0; index < count; index++) {
                        cancellationToken.ThrowIfCancellationRequested();
                        using var radio = WinRtAbi.At(radios.Pointer, (uint)index);
                        _observations.Add(new RadioObservation(this, radio));
                    }
                } catch {
                    ReleaseObservations();
                    throw;
                }
            }
            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>Stops radio state observation without disposing the service.</summary>
    public void StopMonitoring() {
        long request = Interlocked.Increment(ref _monitorRequest);
        WorkerInvocation<bool>.WaitFor(WinRtAbi.RunAsync(() => {
            lock (_monitorGate) {
                // A worker can arrive after this call times out and a newer start installs observations.
                if (_observationRequest < request) {
                    ReleaseObservations();
                }
            }
            return true;
        }), "Stop radio monitoring");
    }

    /// <inheritdoc/>
    public void Dispose() {
        lock (_monitorGate) {
            _disposed = true;
            // If a previous worker failed before releasing the observations, allow disposal to retry.
            if (_observationLease == null) {
                return;
            }
        }
        StopMonitoring();
    }

    internal static DesktopRadioKind ToKind(int value) => value is >= 1 and <= 4 ? (DesktopRadioKind)value : DesktopRadioKind.Other;
    internal static DesktopRadioState ToState(int value) => value is >= 1 and <= 3 ? (DesktopRadioState)value : DesktopRadioState.Unknown;
    internal static DesktopRadioAccessStatus ToAccessStatus(int value) =>
        value is >= 1 and <= 3 ? (DesktopRadioAccessStatus)value : DesktopRadioAccessStatus.Unspecified;
    internal static bool IsApplied(DesktopRadioAccessStatus access, DesktopRadioState effective, DesktopRadioState requested) =>
        access == DesktopRadioAccessStatus.Allowed && effective == requested;

    private static WinRtAbi.Reference OpenFactory() => WinRtAbi.Activate("Windows.Devices.Radios.Radio", StaticsId);

    private static WinRtAbi.Reference GetRadios(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        using var factory = OpenFactory();
        using var operation = WinRtAbi.GetObject(factory.Pointer, 6);
        var radios = WinRtAbi.Complete(operation.Pointer, pointer => WinRtAbi.GetObject(pointer, 8),
            "radio enumeration", OperationTimeout, cancellationToken);
        if (cancellationToken.IsCancellationRequested) {
            radios.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }
        return radios;
    }

    private static RadioSelection SelectRadios(DesktopRadioKind kind, string? name, CancellationToken cancellationToken) {
        using var radios = GetRadios(cancellationToken);
        var selection = new RadioSelection();
        try {
            int count = WinRtAbi.Count(radios.Pointer);
            for (int index = 0; index < count; index++) {
                using var radio = WinRtAbi.At(radios.Pointer, (uint)index);
                if (ToKind(WinRtAbi.GetInt32(radio.Pointer, 11)) == kind &&
                    (string.IsNullOrWhiteSpace(name) || string.Equals(WinRtAbi.GetString(radio.Pointer, 10), name, StringComparison.OrdinalIgnoreCase))) {
                    selection.Radios.Add(radio.Retain());
                }
            }
            if (selection.Radios.Count == 0) {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(name)
                    ? $"No {kind} radios were found."
                    : $"No {kind} radio named '{name}' was found.");
            }
            return selection;
        } catch {
            selection.Dispose();
            throw;
        }
    }

    private static WinRtAbi.Reference RequestAccess() {
        using var factory = OpenFactory();
        return WinRtAbi.GetObject(factory.Pointer, 9);
    }

    private static DesktopRadioSetResult SetState(IntPtr radio, int access, DesktopRadioState state, CancellationToken token) {
        var effectiveAccess = ToAccessStatus(access);
        bool applied = false;
        if (effectiveAccess == DesktopRadioAccessStatus.Allowed) {
            WinRtAbi.Check(WinRtAbi.Method<SetRadioState>(radio, 6)(radio, (int)state, out IntPtr value));
            using var operation = new WinRtAbi.Reference(value);
            // Once dispatched, await the native result before reporting the outcome.
            effectiveAccess = ToAccessStatus(WinRtAbi.Complete(operation.Pointer, pointer => WinRtAbi.GetInt32(pointer, 8),
                "radio state change", Timeout.InfiniteTimeSpan));
            if (effectiveAccess == DesktopRadioAccessStatus.Allowed) {
                var watch = Stopwatch.StartNew();
                while (!(applied = IsApplied(effectiveAccess, ToState(WinRtAbi.GetInt32(radio, 9)), state)) &&
                    watch.Elapsed < StateVerificationTimeout) {
                    token.ThrowIfCancellationRequested();
                    Thread.Sleep(10);
                }
            }
        }
        return new DesktopRadioSetResult(ReadRadio(radio), effectiveAccess,
            effectiveAccess == DesktopRadioAccessStatus.Allowed, applied);
    }

    private static DesktopRadioInfo ReadRadio(IntPtr radio) => new(WinRtAbi.GetString(radio, 10),
        ToKind(WinRtAbi.GetInt32(radio, 11)), ToState(WinRtAbi.GetInt32(radio, 9)));

    private async Task OnObservedChangeAsync(RadioObservation observation) {
        try {
            var radio = await WinRtAbi.RunAsync(() => {
                lock (_monitorGate) {
                    return !_disposed && _observations.Contains(observation) ? ReadRadio(observation.Pointer) : null;
                }
            }).ConfigureAwait(false);
            if (radio != null) {
                NotifyStateChanged(new DesktopRadioStateChangedEventArgs(radio));
            }
        } catch (Exception ex) {
            DesktopManagerDiagnostics.Report($"Desktop radio notification failed: {ex.Message}");
        }
    }

    private void ReleaseObservations() {
        foreach (var observation in _observations) {
            observation.Dispose();
        }
        _observations.Clear();
        _observationLease?.Dispose();
        _observationLease = null;
    }

    private void ThrowIfDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(RadioService));
        }
    }

    private sealed class RadioSelection : IDisposable {
        private readonly WinRtAbi.MtaLease _lease = new();
        internal List<WinRtAbi.Reference> Radios { get; } = new();

        public void Dispose() {
            foreach (var radio in Radios) {
                radio.Dispose();
            }
            _lease.Dispose();
        }
    }

    private sealed class RadioObservation : IDisposable {
        private readonly WinRtAbi.Reference _radio;
        private readonly WinRtEventRegistration _registration;

        internal RadioObservation(RadioService service, WinRtAbi.Reference radio) {
            _radio = radio.Retain();
            try {
                _registration = WinRtEventRegistration.Add<IWinRtRadioChanged>(_radio.Pointer, 7, 8,
                    new WinRtRadioChangedHandler(() => _ = service.OnObservedChangeAsync(this)));
            } catch {
                _radio.Dispose();
                throw;
            }
        }

        internal IntPtr Pointer => _radio.Pointer;

        public void Dispose() {
            _registration.Dispose();
            _radio.Dispose();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetRadioState(IntPtr self, int state, out IntPtr operation);
}

[GeneratedComInterface]
[Guid("fc6aa329-b586-5ebb-9e85-3f6b84ebdf18")]
internal partial interface IWinRtRadioChanged {
    [PreserveSig]
    int Invoke(IntPtr sender, IntPtr arguments);
}

[GeneratedComClass]
internal sealed partial class WinRtRadioChangedHandler(Action callback) : IWinRtRadioChanged {
    public int Invoke(IntPtr sender, IntPtr arguments) {
        callback();
        return 0;
    }
}
#endif
