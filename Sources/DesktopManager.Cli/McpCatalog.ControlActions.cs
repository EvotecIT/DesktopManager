using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static partial class McpCatalog {
    private static McpToolDefinition CreateControlActionTool() =>
        CreateTool("perform_control_action", "Perform Control Action",
            "Preview or send one control action and verify a change in the same window. Require at least one expectation. Never automatically retry uncertain or unverified delivery.",
            CreateObjectSchema(new Dictionary<string, object> {
                ["windowHandle"] = CreateStringSchema("Exact top-level window handle in decimal or hexadecimal."),
                ["handle"] = CreateStringSchema("Child handle. Supply either handle or automationId."),
                ["automationId"] = CreateStringSchema("Unique, exact UI Automation ID."),
                ["processName"] = CreateStringSchema("Exact process name without extension. Required with process filters."),
                ["action"] = CreateStringSchema("invoke, set-text or send-keys."),
                ["mode"] = CreateStringSchema("preview (default), background or foreground. Never activates the window."),
                ["text"] = CreateStringSchema("New text for set-text."),
                ["keys"] = CreateArraySchema("Sequence for send-keys.", CreateStringSchema("Virtual key name.")),
                ["resultHandle"] = CreateStringSchema("Optional result control handle. Defaults to the target."),
                ["resultAutomationId"] = CreateStringSchema("Exact result ID instead of resultHandle."),
                ["expectedText"] = CreateStringSchema("Complete, case-sensitive text."),
                ["expectedChecked"] = CreateBooleanSchema("Expected check state."),
                ["expectedEnabled"] = CreateBooleanSchema("Expected enabled state."),
                ["timeoutMs"] = CreateIntegerSchema("Verification timeout from 1 to 60000 ms. Defaults to 5000.")
            }, new[] { "windowHandle", "action" }), readOnly: false);

    private static DesktopControlActionResult PerformControlAction(JsonElement args, McpSafetyPolicy? policy) {
        if (args.ValueKind != JsonValueKind.Object) {
            throw new CommandLineException("Supply an object of control action arguments.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in args.EnumerateObject()) {
            JsonElement value = property.Value;
            bool valid = property.Name switch {
                "windowHandle" or "handle" or "automationId" or "processName" or "action" or "mode" or
                    "text" or "resultHandle" or "resultAutomationId" or "expectedText" => value.ValueKind == JsonValueKind.String,
                "keys" => value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(
                    key => key.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(key.GetString())),
                "expectedChecked" or "expectedEnabled" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "timeoutMs" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
                _ => false
            };
            if (!valid || !names.Add(property.Name)) {
                throw new CommandLineException($"Unknown, repeated or invalid control action property '{property.Name}'.");
            }
        }
        string? process = ReadOptionalString(args, "processName");
        string? mode = ReadOptionalString(args, "mode");
        var interaction = DesktopOperations.ParseInteractionMode(mode);
        if (interaction != DesktopInteractionMode.Preview &&
            (policy == null || !policy.AllowMutations || policy.DryRun ||
                (interaction == DesktopInteractionMode.Foreground && !policy.AllowForegroundInput))) {
            throw new CommandLineException("The server policy does not permit this action mode.");
        }
        return DesktopOperations.PerformControlAction(
            ReadRequiredString(args, "action"), mode, ReadRequiredString(args, "windowHandle"),
            ReadOptionalString(args, "handle"), ReadOptionalString(args, "automationId"), ReadOptionalString(args, "text"),
            names.Contains("keys") ? ReadStringList(args, "keys") : null,
            ReadOptionalString(args, "resultHandle"), ReadOptionalString(args, "resultAutomationId"),
            ReadOptionalString(args, "expectedText"), ReadNullableBool(args, "expectedChecked"),
            ReadNullableBool(args, "expectedEnabled"), ReadInt(args, "timeoutMs") ?? 5000,
            actual => (process == null || actual.Equals(process, StringComparison.OrdinalIgnoreCase)) &&
                (policy == null || policy.AllowsObservedProcess(actual)));
    }
}
