using System;
using System.Collections.Generic;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static partial class McpCatalog {
    private static DesktopInteractionReadiness DiagnoseInteraction(JsonElement args, McpSafetyPolicy? policy) {
        if (args.ValueKind != JsonValueKind.Object) {
            throw new CommandLineException("Supply an exact window handle.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in args.EnumerateObject()) {
            if (property.Name is not ("windowHandle" or "processName") || !names.Add(property.Name) ||
                property.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(property.Value.GetString())) {
                throw new CommandLineException("Supply windowHandle and optionally processName once each as nonempty strings.");
            }
        }
        string? process = ReadOptionalString(args, "processName");
        return DesktopOperations.DiagnoseInteraction(ReadRequiredString(args, "windowHandle"),
            actual => (process == null || actual.Equals(process, StringComparison.OrdinalIgnoreCase)) &&
                (policy == null || policy.AllowsObservedProcess(actual)));
    }
}
