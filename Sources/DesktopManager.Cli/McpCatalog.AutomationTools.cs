using System;
using System.Collections.Generic;
using System.Linq;

namespace DesktopManager.Cli;

internal static partial class McpCatalog {
    internal static readonly Lazy<McpToolDefinition[]> AutomationTools = new(CreateAutomationTools);

    internal static bool IsAutomationTool(string name) => AutomationTools.Value.Any(t => t.Name == name);

    private static McpToolDefinition[] CreateAutomationTools() {
        var window = new Dictionary<string, object> {
            ["windowHandle"] = CreateStringSchema("Exact window handle."),
            ["processName"] = CreateStringSchema("Exact process name, without extension. Required for filtered mutations.")
        };
        var selector = new Dictionary<string, object>(window) {
            ["handle"] = CreateStringSchema("Child handle instead of automationId."),
            ["automationId"] = CreateStringSchema("Unique, exact automation ID.")
        };
        var step = CreateObjectSchema(new() {
            ["action"] = CreateStringSchema("invoke or set-text"),
            ["automationId"] = CreateStringSchema("Exact target ID."),
            ["textParameter"] = CreateStringSchema("Name of the replacement text parameter."),
            ["resultAutomationId"] = CreateStringSchema("Result ID if different."),
            ["expectedParameter"] = CreateStringSchema("Name of the expected text parameter."),
            ["expectedChecked"] = CreateBooleanSchema("Expected check state."),
            ["expectedEnabled"] = CreateBooleanSchema("Expected enabled state.")
        }, ["action", "automationId"]);
        var action = CreateControlActionTool().InputSchema;
        return [
            CreateTool("desktop_doctor", "Desktop doctor", "Report server permissions. Include a window for foreground readiness.", CreateObjectSchema(window), true),
            CreateTool("inspect_application", "Inspect application", "List visible windows or inspect up to 128 addressable controls by windowHandle. Omits text.", CreateObjectSchema(window), true),
            CreateTool("find_element", "Find element", "Resolve exactly one child and inspect its capabilities.", CreateObjectSchema(selector, ["windowHandle"]), true),
            CreateTool("observe_application", "Observe application", "Save a metadata baseline for get_changes in this session.", CreateObjectSchema(window, ["windowHandle"]), true),
            CreateTool("get_changes", "Get changes", "Compare current metadata against a fixed observation. Reports added, changed and removed controls.",
                CreateObjectSchema(new() { ["observationId"] = CreateStringSchema("ID from observe_application.") }, ["observationId"]), true),
            CreateTool("highlight_element", "Highlight element", "Briefly outline one control without activating it.", CreateObjectSchema(selector, ["windowHandle"]), false),
            CreateTool("preview_action", "Preview action", "Check target, result and expectation without dispatch. Only preview mode is permitted.", action, true),
            CreateTool("perform_action", "Perform action", "Preview by default. Choose background or foreground to act once. Returns a receipt. Never retry uncertain delivery.", action, false),
            CreateTool("wait_for_state", "Wait for state", "Wait for one or more matching flags on a pinned control. Stops after 64 changes or timeout.",
                CreateObjectSchema(new(selector) {
                    ["expectedEnabled"] = CreateBooleanSchema("Expected enabled state."),
                    ["expectedChecked"] = CreateBooleanSchema("Expected check state."),
                    ["expectedVisible"] = CreateBooleanSchema("Expected visibility."),
                    ["timeoutMs"] = CreateIntegerSchema("1 to 60000 ms. Defaults to 5000.")
                }, ["windowHandle"]), true),
            CreateTool("verify_action", "Verify action", "Retrieve verification evidence from a previous perform_action. Does not replay it.",
                CreateObjectSchema(new() { ["receiptId"] = CreateStringSchema("ID from perform_action.") }, ["receiptId"]), true),
            CreateTool("run_workflow", "Run workflow", "Start one bounded run. Inspect get_session_report for completion. Stops on the first failure.",
                CreateObjectSchema(new(window) {
                    ["mode"] = CreateStringSchema("preview (default) or background."),
                    ["workflow"] = CreateObjectSchema(new() {
                        ["version"] = CreateIntegerSchema("Use 1."),
                        ["steps"] = CreateArraySchema("1 to 16 steps. Each needs an expectation.", step)
                    }, ["version", "steps"]),
                    ["parameters"] = new { type = "object", additionalProperties = new { type = "string" } }
                }, ["windowHandle", "workflow"]), false),
            CreateTool("get_session_report", "Session report", "Return receipt summaries and the current or last workflow result without text.", CreateObjectSchema(), true),
            CreateTool("stop_session", "Stop session", "Request cancellation of this server's workflow and forget observations and receipts. Does not undo completed writes.", CreateObjectSchema(), true)
        ];
    }
}
