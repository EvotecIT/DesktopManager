namespace DesktopManager.PowerShell;

/// <summary>Registers for supported Windows radio state changes.</summary>
[Cmdlet(VerbsLifecycle.Register, "DesktopRadioEvent")]
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.14393.0")]
public sealed class CmdletRegisterDesktopRadioEvent : PSCmdlet {
    /// <summary><para type="description">Optional script block invoked for each state change.</para></summary>
    [Parameter]
    public ScriptBlock Action;

    /// <summary><para type="description">Optional duration before automatic unregistration.</para></summary>
    [Parameter]
    public TimeSpan Duration;

    /// <summary>Registers the radio watcher.</summary>
    protected override void BeginProcessing() {
        var service = new RadioService(DisposeWatcher);
        PSEventSubscriber subscriber = null;
        try {
            service.StartMonitoringAsync().GetAwaiter().GetResult();
            subscriber = Events.SubscribeEvent(service, nameof(RadioService.StateChanged), "DesktopRadio", null, Action, true, false);
            EventSubscriptionExpiration.Schedule(Duration, () => Unsubscribe(subscriber, service));
        } catch {
            Unsubscribe(subscriber, service);
            throw;
        }
        WriteObject(subscriber);
    }

    private void Unsubscribe(PSEventSubscriber subscriber, RadioService service) {
        try {
            if (subscriber != null) {
                Events.UnsubscribeEvent(subscriber);
            }
        } finally {
            DisposeWatcher(service);
        }
    }

    private static void DisposeWatcher(RadioService service) {
        try {
            service.Dispose();
        } catch (Exception ex) {
            // PowerShell still has to remove the subscription after this callback returns.
            DesktopManagerDiagnostics.Report($"Radio watcher cleanup failed: {ex.Message}");
        }
    }
}
