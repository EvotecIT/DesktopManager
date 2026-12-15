using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static partial class McpCatalog {
    private static McpToolDefinition CreateControlObservationTool(bool watch) {
        var properties = new Dictionary<string, object> {
            ["windowHandle"] = CreateStringSchema("Exact window handle in decimal or hexadecimal."),
            ["handle"] = CreateStringSchema("Native child handle. Supply either handle or automationId."),
            ["automationId"] = CreateStringSchema("Unique, exact automation ID in the selected window."),
            ["processName"] = CreateStringSchema("Optional exact owner process name without its extension.")
        };
        if (watch) {
            properties["durationMs"] = CreateIntegerSchema("Watch for 1 to 60000 ms after resolution. Default 5000.");
            properties["intervalMs"] = CreateIntegerSchema("Poll every 25 to 5000 ms. Default 100.");
            properties["maxChanges"] = CreateIntegerSchema("Stop after 1 to 64 changes. Default 16.");
        }
        var schema = CreateObjectSchema(properties, new[] { "windowHandle" });
        return watch
            ? CreateTool("watch_control", "Watch Control",
                "Return a bounded batch of initial state, changed fields and terminal status. Does not expose control text or switch targets.",
                schema, readOnly: true)
            : CreateTool("resolve_control", "Resolve Control",
                "Resolve one exact control for inspection or a verified action. Return current state and direct provider capabilities without text.",
                schema, readOnly: true);
    }

    private static bool ReadControlUpdates(JsonElement args, bool watch, McpSafetyPolicy? policy, out object result, out string? error) {
        if (args.ValueKind != JsonValueKind.Object) {
            throw new CommandLineException("Supply an object of control selectors.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in args.EnumerateObject()) {
            bool valid = property.Name switch {
                "windowHandle" or "handle" or "automationId" or "processName" => property.Value.ValueKind == JsonValueKind.String,
                "durationMs" or "intervalMs" or "maxChanges" => watch && property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetInt32(out _),
                _ => false
            };
            if (!valid || !names.Add(property.Name)) {
                throw new CommandLineException($"Unknown, repeated or invalid control observation property '{property.Name}'.");
            }
        }
        string? process = ReadOptionalString(args, "processName");
        var updates = DesktopOperations.ReadControlUpdates(watch, ReadRequiredString(args, "windowHandle"),
            ReadOptionalString(args, "handle"), ReadOptionalString(args, "automationId"),
            ReadInt(args, "durationMs") ?? 5000, ReadInt(args, "intervalMs") ?? 100, ReadInt(args, "maxChanges") ?? 16,
            actual => (process == null || actual.Equals(process, StringComparison.OrdinalIgnoreCase)) &&
                (policy == null || policy.AllowsObservedProcess(actual))).ToArray();
        var last = updates[updates.Length - 1];
        result = watch ? new { updates } : updates[0];
        error = last.Kind == "unavailable" ? last.Reason : null;
        return error == null;
    }
}
