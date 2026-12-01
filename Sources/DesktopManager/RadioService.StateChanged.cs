#if NET8_0_OR_GREATER || NETFRAMEWORK
using System.Threading;

namespace DesktopManager;

public sealed partial class RadioService {
    private readonly object _subscriberGate = new();
    private EventHandler<DesktopRadioStateChangedEventArgs>? _stateChanged;
    private EventHandler<DesktopRadioStateChangedEventArgs>? _ownerSubscription;
    private Action<RadioService>? _releaseOwner;

    /// <summary>Creates a radio service.</summary>
    public RadioService() { }

    // PowerShell adds its handler before publishing the subscription. Bind cleanup to that
    // handler's removal so the event manager cannot miss it during registration.
    internal RadioService(Action<RadioService> releaseOwner) => _releaseOwner = releaseOwner;

    /// <summary>Raised when an observed Windows radio changes state.</summary>
    public event EventHandler<DesktopRadioStateChangedEventArgs>? StateChanged {
        add {
            lock (_subscriberGate) {
                _stateChanged += value;
                if (_releaseOwner != null && _ownerSubscription == null) {
                    _ownerSubscription = value;
                }
            }
        }
        remove {
            Action<RadioService>? release = null;
            lock (_subscriberGate) {
                _stateChanged -= value;
                if (value != null && value == _ownerSubscription) {
                    release = _releaseOwner;
                    _releaseOwner = null;
                    _ownerSubscription = null;
                }
            }
            release?.Invoke(this);
        }
    }

    internal void NotifyStateChanged(DesktopRadioStateChangedEventArgs args) {
        var handlers = Volatile.Read(ref _stateChanged);
        if (handlers == null) {
            return;
        }

        foreach (EventHandler<DesktopRadioStateChangedEventArgs> handler in handlers.GetInvocationList()) {
            try {
                handler(this, args);
            } catch (Exception ex) {
                DesktopManagerDiagnostics.Report($"Desktop radio notification handler failed: {ex.Message}");
            }
        }
    }
}
#endif
