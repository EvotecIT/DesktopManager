using System;
using System.Collections.Generic;

namespace DesktopManager.Cli;

internal static partial class DesktopOperations {
    internal static DesktopInteractionMode ParseInteractionMode(string? mode) => mode?.ToLowerInvariant() switch {
        null or "preview" => DesktopInteractionMode.Preview,
        "foreground" => DesktopInteractionMode.Foreground,
        "background" => DesktopInteractionMode.Background,
        _ => throw new CommandLineException("Use preview, foreground or background for the interaction mode.")
    };

    internal static int RunControlAction(CommandLineArguments args) {
        args.ValidateActionOptions("window-handle", "handle", "automation-id", "action", "mode", "text", "key",
            "result-handle", "result-automation-id", "expected-text", "expected-checked", "expected-enabled", "timeout-ms", "json");
        bool? ExpectedFlag(string name) {
            if (!args.HasFlag(name)) {
                return null;
            }
            return bool.TryParse(args.GetOption(name), out bool value)
                ? value : throw new CommandLineException($"Supply true or false for '--{name}'.");
        }
        DesktopControlActionResult result = PerformControlAction(
            args.GetRequiredOption("action"), args.GetOption("mode"), args.GetRequiredOption("window-handle"),
            args.GetOption("handle"), args.GetOption("automation-id"), args.GetOption("text"),
            args.HasFlag("key") ? args.GetOptions("key") : null,
            args.GetOption("result-handle"), args.GetOption("result-automation-id"), args.GetOption("expected-text"),
            ExpectedFlag("expected-checked"), ExpectedFlag("expected-enabled"),
            args.HasFlag("timeout-ms") ? args.GetRequiredIntOption("timeout-ms") : 5000);
        if (args.GetBoolFlag("json")) {
            OutputFormatter.WriteJson(result);
        } else {
            Console.WriteLine($"{result.Outcome} reason={result.Reason} applied={result.Applied?.ToString() ?? "unknown"} verified={result.Verified} matchedBefore={result.MatchedBefore} background={result.SupportsBackground} interruption={result.InterruptionReason} modifierReleaseFailed={result.ModifierReleaseFailed}");
        }
        return result.Success ? 0 : 1;
    }

    internal static DesktopControlActionResult PerformControlAction(string action, string? mode, string windowHandle,
        string? handle, string? automationId, string? text, IReadOnlyList<string>? keys, string? resultHandle,
        string? resultAutomationId, string? expectedText, bool? expectedChecked, bool? expectedEnabled, int timeout,
        Func<string, bool>? allowProcess = null) {
        return ExecuteCore(() => new DesktopAutomationService().PerformControlAction(new DesktopControlActionRequest {
            Action = action.ToLowerInvariant() switch {
                "invoke" => DesktopControlAction.Invoke,
                "set-text" => DesktopControlAction.SetText,
                "send-keys" => DesktopControlAction.SendKeys,
                _ => throw new CommandLineException("Use invoke, set-text or send-keys for the action.")
            },
            Mode = ParseInteractionMode(mode),
            WindowHandle = ActionHandle(windowHandle),
            ControlHandle = ActionHandle(handle),
            AutomationId = automationId,
            Text = text,
            Keys = keys == null ? null : ParseVirtualKeys(keys),
            ResultHandle = ActionHandle(resultHandle),
            ResultAutomationId = resultAutomationId,
            ExpectedText = expectedText,
            ExpectedChecked = expectedChecked,
            ExpectedEnabled = expectedEnabled,
            TimeoutMilliseconds = timeout
        }, allowProcess));
    }

    private static IntPtr ActionHandle(string? value) {
        if (value == null) {
            return IntPtr.Zero;
        }
        IntPtr handle = DesktopHandleParser.Parse(value);
        return handle != IntPtr.Zero ? handle : throw new CommandLineException("Explicit handles must be nonzero.");
    }
}
