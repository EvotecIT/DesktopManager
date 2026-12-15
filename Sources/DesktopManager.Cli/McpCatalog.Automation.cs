using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static partial class McpCatalog {
    private static bool CallAutomation(string name, JsonElement args, McpSafetyPolicy? policy, AutomationSession? session,
        out object result, out string? error) {
        try {
            policy ??= new McpSafetyPolicy(false, false, false);
            var decision = policy.EvaluateToolCall(name, args);
            if (decision.Kind != McpToolSafetyDecisionKind.Allow) {
                throw new CommandLineException(decision.Message ?? "Mutation disabled.");
            }
            error = null;
            if (args.ValueKind == JsonValueKind.Undefined) {
                args = JsonSerializer.SerializeToElement(new { });
            }
            AutomationSession Session() => session ?? throw new CommandLineException("A server session is required.");
            string? process = ReadOptionalString(args, "processName");
            bool Allow(string actual) => (process == null || actual.Equals(process, StringComparison.OrdinalIgnoreCase)) &&
                policy.AllowsObservedProcess(actual);
            IntPtr Window() => DesktopHandleParser.Parse(ReadRequiredString(args, "windowHandle"));
            switch (name) {
                case "preview_action":
                case "perform_action":
                    if (name == "preview_action" && DesktopOperations.ParseInteractionMode(ReadOptionalString(args, "mode")) != DesktopInteractionMode.Preview) {
                        throw new CommandLineException("preview_action only accepts preview mode.");
                    }
                    var recorder = name == "perform_action" ? Session() : null;
                    var action = PerformControlAction(args, policy);
                    result = recorder?.Remember(action) ?? action;
                    error = action.Reason;
                    return action.Success;
                case "find_element":
                    return ReadControlUpdates(args, false, policy, out result, out error);
                case "desktop_doctor":
                    RequireFields(args, "windowHandle", "processName");
                    var readiness = args.TryGetProperty("windowHandle", out _) ? DiagnoseInteraction(args, policy) : null;
                    result = new { policy = policy.ToModel(), readiness };
                    error = readiness?.Reason == "process-blocked" ? readiness.Reason : null;
                    return error == null;
                case "inspect_application":
                case "observe_application":
                    RequireFields(args, "windowHandle", "processName");
                    if (name == "inspect_application" && !args.TryGetProperty("windowHandle", out _)) {
                        result = new { windows = AppInventory.List(Allow) };
                    } else {
                        var snapshot = AppInventory.Read(Window(), Allow);
                        result = name == "inspect_application" ? snapshot : Session().Observe(snapshot);
                    }
                    return true;
                case "get_changes":
                    RequireFields(args, "observationId");
                    var baseline = Session().Get(ReadRequiredString(args, "observationId"));
                    result = AppInventory.Read(DesktopHandleParser.Parse(baseline.Window.WindowHandle), Allow, baseline.Window).ChangesFrom(baseline);
                    return true;
                case "verify_action":
                    RequireFields(args, "receiptId");
                    var receipt = Session().Verify(ReadRequiredString(args, "receiptId"));
                    result = receipt;
                    error = receipt.Verified ? null : receipt.Reason ?? "not-verified";
                    return receipt.Verified;
                case "run_workflow":
                    RequireFields(args, "windowHandle", "processName", "mode", "workflow", "parameters");
                    if (!args.TryGetProperty("workflow", out var document)) {
                        throw new CommandLineException("Provide an inline version 1 workflow.");
                    }
                    var flow = ControlWorkflow.Parse<ControlWorkflow>(document.GetRawText());
                    var values = args.TryGetProperty("parameters", out var bindings)
                        ? ControlWorkflow.Parse<Dictionary<string, string>>(bindings.GetRawText()) : new();
                    var mode = DesktopOperations.ParseInteractionMode(ReadOptionalString(args, "mode"));
                    var requests = flow.Bind(Window(), mode, values);
                    var owner = AppInventory.Owner(Window(), Allow);
                    result = Session().Begin(requests, Allow, owner.ProcessId);
                    return true;
                case "get_session_report":
                case "stop_session":
                    RequireFields(args);
                    result = name == "stop_session" ? Session().Stop() : Session().Report();
                    return true;
                default:
                    return InspectState(name, args, Allow, out result, out error);
            }
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException) {
            error = "Invalid arguments or unavailable desktop target.";
            result = new { error };
            return false;
        }
    }

    private static void RequireFields(JsonElement args, params string[] fields) {
        if (args.ValueKind != JsonValueKind.Object) {
            throw new CommandLineException("Expected an object.");
        }
        var allowed = new HashSet<string>(fields, StringComparer.Ordinal);
        foreach (var p in args.EnumerateObject()) {
            bool valid = p.Name switch {
                "workflow" or "parameters" => p.Value.ValueKind == JsonValueKind.Object,
                "expectedChecked" or "expectedEnabled" or "expectedVisible" => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "timeoutMs" => p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out int ms) && ms is >= 1 and <= 60000,
                _ => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString())
            };
            if (!valid || !allowed.Remove(p.Name)) {
                throw new CommandLineException("Invalid, unknown or repeated property.");
            }
        }
    }

    private static bool InspectState(string name, JsonElement args, Func<string, bool> allow, out object result, out string? error) {
        bool highlight = name == "highlight_element";
        RequireFields(args, highlight ? ["windowHandle", "processName", "handle", "automationId"] :
            ["windowHandle", "processName", "handle", "automationId", "expectedEnabled", "expectedVisible", "expectedChecked", "timeoutMs"]);
        var handle = ReadOptionalString(args, "handle");
        var selector = new DesktopControlSelector(DesktopHandleParser.Parse(ReadRequiredString(args, "windowHandle")),
            handle == null ? IntPtr.Zero : DesktopHandleParser.Parse(handle), ReadOptionalString(args, "automationId"));
        if (!selector.IsValid || (handle != null && selector.ControlHandle == IntPtr.Zero)) {
            throw new CommandLineException("Select one control.");
        }
        error = null;
        var service = new DesktopAutomationService();
        if (highlight) {
            var update = service.ResolveControl(selector, allow);
            if (update.State == null || !ElementHighlight.Show(update.State)) {
                throw new CommandLineException("No visible bounds to highlight.");
            }
            result = update;
            return true;
        }
        bool? enabled = ReadNullableBool(args, "expectedEnabled");
        bool? visible = ReadNullableBool(args, "expectedVisible");
        bool? check = ReadNullableBool(args, "expectedChecked");
        if (enabled == null && visible == null && check == null) {
            throw new CommandLineException("Specify at least one expected state.");
        }
        foreach (var update in service.WatchControl(selector, ReadInt(args, "timeoutMs") ?? 5000, 100, 64, default, allow)) {
            if (update.State is { } state && (enabled == null || enabled == state.IsEnabled) &&
                (visible == null || visible == state.IsVisible) && (check == null || check == state.IsChecked)) {
                result = update;
                return true;
            }
            error = update.Reason;
        }
        error ??= "state-not-observed";
        result = new { error };
        return false;
    }
}
