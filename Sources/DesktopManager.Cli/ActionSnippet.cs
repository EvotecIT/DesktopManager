using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static class ActionSnippet {
    internal static string Create(DesktopControlActionRequest r, int language) {
        var args = new Dictionary<string, object> {
            ["windowHandle"] = $"0x{r.WindowHandle.ToInt64():X}",
            ["mode"] = "preview", ["action"] = r.Text == null ? "invoke" : "set-text"
        };
        if (r.AutomationId != null) {
            args["automationId"] = r.AutomationId;
        } else {
            args["handle"] = $"0x{r.ControlHandle.ToInt64():X}";
        }
        if (r.ResultAutomationId != null) {
            args["resultAutomationId"] = r.ResultAutomationId;
        } else if (r.ResultHandle != IntPtr.Zero) {
            args["resultHandle"] = $"0x{r.ResultHandle.ToInt64():X}";
        }
        if (r.Text != null) {
            args["text"] = "REPLACE_INPUT";
        }
        if (r.ExpectedText != null) {
            args["expectedText"] = r.ExpectedText == r.Text ? "REPLACE_INPUT" : "REPLACE_EXPECTED";
        }
        if (r.ExpectedChecked.HasValue) {
            args["expectedChecked"] = r.ExpectedChecked.Value;
        }
        if (r.ExpectedEnabled.HasValue) {
            args["expectedEnabled"] = r.ExpectedEnabled.Value;
        }
        if (language == 3) {
            return JsonSerializer.Serialize(new { name = "preview_action", arguments = args }, ControlWorkflow.Format);
        }
        string Property(string key) => (key == "handle" && language == 2) ? "ControlHandle" : char.ToUpperInvariant(key[0]) + key.Substring(1);
        string CSharp(string key, object value) => key switch {
            "action" => "DesktopControlAction." + r.Action,
            "mode" => "DesktopInteractionMode.Preview",
            "handle" or "windowHandle" or "resultHandle" => $"DesktopHandleParser.Parse({JsonSerializer.Serialize(value)})",
            _ => JsonSerializer.Serialize(value)
        };
        if (language == 2) {
            return "using DesktopManager;\n\nvar result = new DesktopAutomationService().PerformControlAction(new DesktopControlActionRequest {\n" +
                string.Join(",\n", args.Select(p => $"    {Property(p.Key)} = {CSharp(p.Key, p.Value)}")) + "\n});";
        }
        if (args.Values.OfType<string>().Any(s => s.Any(c => !char.IsAsciiLetterOrDigit(c) && !"_.-".Contains(c)))) {
            return "Use C# or MCP for IDs containing special characters.";
        }
        string Flag(string key) => string.Concat(key.Select(c => char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : c.ToString()));
        if (language == 1) {
            return "desktopmanager control perform " + string.Join(" ", args.Select(p => $"--{Flag(p.Key)} \"{p.Value}\""));
        }
        string PowerShell(string key, object value) => value is bool flag ? (flag ? "$true" : "$false") :
            key == "action" ? r.Action.ToString() : $"'{value}'";
        return "Invoke-DesktopControlAction " + string.Join(" ", args.Select(p => $"-{Property(p.Key)} {PowerShell(p.Key, p.Value)}"));
    }
}
