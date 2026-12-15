using System;
using System.Management.Automation;
using System.Threading;

namespace DesktopManager.PowerShell;

/// <summary>Watch one control and emit its initial state, changed fields and stop reason.</summary>
/// <para type="description">Observes the same resolved control for a bounded period. Unchanged samples are suppressed. Text changes are reported only for complete, unrestricted values and the content is omitted.</para>
/// <example>
///   <summary>Watch for a status change</summary>
///   <prefix>PS&gt; </prefix>
///   <code>$wnd = Get-DesktopWindow -Name "*Editor*" | Select-Object -First 1
/// Watch-DesktopControl -WindowHandle $wnd.Handle -AutomationId Status -MaxChanges 1 -DurationMilliseconds 10000</code>
///   <para>Replace Status with the application's exact automation ID. The watch ends after one change, ten seconds or loss of the target.</para>
/// </example>
[Cmdlet(VerbsCommon.Watch, "DesktopControl")]
[OutputType(typeof(DesktopControlUpdate))]
public sealed class CmdletWatchDesktopControl : DesktopControlSelectorCommand {
    private CancellationTokenSource _cancellation;

    /// <para type="description">Observation time after resolution in milliseconds, from 1 to 60000.</para>
    [Parameter]
    [PSDefaultValue(Value = 5000)]
    [ValidateRange(1, 60000)]
    public int DurationMilliseconds { get; set; } = 5000;

    /// <para type="description">Polling interval in milliseconds, from 25 to 5000.</para>
    [Parameter]
    [PSDefaultValue(Value = 100)]
    [ValidateRange(25, 5000)]
    public int IntervalMilliseconds { get; set; } = 100;

    /// <para type="description">Maximum change records to emit, from 1 to 64. Excludes initial and terminal records.</para>
    [Parameter]
    [PSDefaultValue(Value = 16)]
    [ValidateRange(1, 64)]
    public int MaxChanges { get; set; } = 16;

    /// <inheritdoc/>
    protected override void ProcessRecord() {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        try {
            if (Stopping) {
                return;
            }
            var service = new DesktopAutomationService();
            foreach (var update in service.WatchControl(CreateSelector(), DurationMilliseconds, IntervalMilliseconds, MaxChanges, cancellation.Token)) {
                if (Stopping) {
                    break;
                }
                WriteObject(update);
            }
        } finally {
            _cancellation = null;
        }
    }

    /// <inheritdoc/>
    protected override void StopProcessing() {
        try {
            _cancellation?.Cancel();
        } catch (ObjectDisposedException) {
            // The watch finished between the stop request and cancellation.
        }
        base.StopProcessing();
    }
}
