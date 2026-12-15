using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopManager.Cli;

internal static partial class DesktopOperations {
    internal static int RunControlObservation(CommandLineArguments args, bool watch) {
        if (watch) {
            args.ValidateActionOptions("window-handle", "handle", "automation-id", "duration-ms", "interval-ms", "max-changes", "json");
        } else {
            args.ValidateActionOptions("window-handle", "handle", "automation-id", "json");
        }
        int Number(string name, int fallback) => args.HasFlag(name) ? args.GetRequiredIntOption(name) : fallback;
        var updates = ReadControlUpdates(watch, args.GetRequiredOption("window-handle"), args.GetOption("handle"),
            args.GetOption("automation-id"), Number("duration-ms", 5000), Number("interval-ms", 100), Number("max-changes", 16));
        if (args.GetBoolFlag("json")) {
            var records = updates.ToArray();
            if (watch) {
                OutputFormatter.WriteJson(records);
            } else {
                OutputFormatter.WriteJson(records[0]);
            }
            return records[records.Length - 1].Kind == "unavailable" ? 1 : 0;
        }

        foreach (var update in updates) {
            var state = update.State;
            string detail = state == null ? update.Reason ?? string.Empty :
                $"source={state.Source} window={state.WindowHandle} control={state.Handle ?? state.AutomationId} enabled={state.IsEnabled} visible={state.IsVisible} checked={state.IsChecked} focused={state.IsFocused} readOnly={state.IsReadOnly} textComparable={state.CanCompareText} invoke={state.SupportsInvoke} setText={state.SupportsSetText} sendKeys={state.SupportsSendKeys} changed={string.Join(",", update.ChangedProperties)}";
            Console.WriteLine($"{update.ElapsedMilliseconds}ms {update.Kind} {detail}");
            if (update.Kind == "unavailable") {
                return 1;
            }
        }
        return 0;
    }

    internal static IEnumerable<DesktopControlUpdate> ReadControlUpdates(bool watch, string window, string? handle,
        string? automationId, int duration, int interval, int limit, Func<string, bool>? allowProcess = null) {
        return ExecuteCore<IEnumerable<DesktopControlUpdate>>(() => {
            var selector = new DesktopControlSelector(ActionHandle(window), ActionHandle(handle), automationId);
            var service = new DesktopAutomationService();
            return watch
                ? service.WatchControl(selector, duration, interval, limit, default, allowProcess)
                : new[] { service.ResolveControl(selector, allowProcess) };
        });
    }
}
