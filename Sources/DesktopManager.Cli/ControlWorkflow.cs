using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace DesktopManager.Cli;

// A recording carries selectors and parameter names, never observed content,
// process-local handles, key sequences, script source or an execution mode.
internal sealed record ControlStep(string AutomationId, string Action, string? TextParameter = null,
    string? ResultAutomationId = null, string? ExpectedParameter = null, bool? ExpectedChecked = null, bool? ExpectedEnabled = null);

internal sealed record ControlWorkflow(int Version, ControlStep[] Steps) {
    internal static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.General) {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        MaxDepth = 8
    };

    internal static T Parse<T>(string json) where T : class {
        try {
            if (json.Length <= 262144 && JsonSerializer.Deserialize<T>(json, Format) is T value) {
                return value;
            }
        } catch (JsonException) {
            // Do not echo parameter values or file contents.
        }
        throw new CommandLineException("Invalid workflow or parameters. Use version 1 and unique, case-sensitive properties.");
    }

    // Validate an imported document before replacing the current recording. Bind
    // placeholder values so structural rules stay identical to playback.
    internal static ControlWorkflow Open(string json) {
        var flow = Parse<ControlWorkflow>(json);
        var placeholders = new Dictionary<string, string>(StringComparer.Ordinal);
        if (flow.Steps is { Length: <= 16 }) {
            foreach (var step in flow.Steps) {
                if (step?.TextParameter is string input) {
                    placeholders[input] = string.Empty;
                }
                if (step?.ExpectedParameter is string expected) {
                    placeholders[expected] = string.Empty;
                }
            }
        }
        flow.Bind(new IntPtr(1), DesktopInteractionMode.Preview, placeholders);
        return flow;
    }

    internal DesktopControlActionRequest[] Bind(IntPtr window, DesktopInteractionMode mode, Dictionary<string, string> parameters) {
        if (Version != 1 || Steps == null || Steps.Length is < 1 or > 16 || mode == DesktopInteractionMode.Foreground) {
            throw new CommandLineException("Use workflow version 1 with 1 to 16 steps in preview or background mode.");
        }
        var used = new HashSet<string>(StringComparer.Ordinal);
        string? Value(string? name) {
            if (name == null) {
                return null;
            }
            if (name.Length is < 1 or > 64 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ||
                !parameters.TryGetValue(name, out string? value) || value == null) {
                throw new CommandLineException("Each text parameter needs a named string binding.");
            }
            used.Add(name);
            return value;
        }
        var requests = new List<DesktopControlActionRequest>();
        foreach (ControlStep step in Steps) {
            if (step == null || step.Action is not ("invoke" or "set-text")) {
                throw new CommandLineException("Only invoke and set-text are recordable.");
            }
            var request = new DesktopControlActionRequest {
                WindowHandle = window, Mode = mode, AutomationId = step.AutomationId,
                Action = step.Action == "invoke" ? DesktopControlAction.Invoke : DesktopControlAction.SetText,
                ResultAutomationId = step.ResultAutomationId, Text = Value(step.TextParameter),
                ExpectedText = Value(step.ExpectedParameter), ExpectedChecked = step.ExpectedChecked,
                ExpectedEnabled = step.ExpectedEnabled
            };
            if (request.Validate() is string error) {
                throw new CommandLineException($"Invalid step {requests.Count + 1} ({error}).");
            }
            requests.Add(request);
        }
        if (parameters.Count != used.Count) {
            throw new CommandLineException("Unused workflow parameter.");
        }
        return requests.ToArray();
    }

    internal static WorkflowRun Execute(DesktopControlActionRequest[] requests, Func<string, bool> allow,
        uint owner, CancellationToken token) {
        var results = new List<DesktopControlActionResult>();
        var service = new DesktopAutomationService();
        using var lease = DesktopInteractionLease.TryAcquire(requests[0].WindowHandle, requests[0].Mode);
        if (lease == null) {
            return new("interaction-busy", results);
        }
        foreach (var request in requests) {
            if (token.IsCancellationRequested) {
                return new("cancelled", results);
            }
            var result = service.PerformControlAction(request, allow, owner, token, lease);
            results.Add(result);
            if (!result.Success) {
                return new(result.Reason == "cancelled" ? "cancelled" : "stopped", results);
            }
        }
        return new(requests[0].Mode == DesktopInteractionMode.Preview ? "preview" : "verified", results);
    }

    internal static int Run(CommandLineArguments args) {
        args.ValidateActionOptions("file", "parameters", "window-handle", "process-name", "mode", "json");
        var mode = DesktopOperations.ParseInteractionMode(args.GetOption("mode"));
        var handle = DesktopHandleParser.Parse(args.GetRequiredOption("window-handle"));
        var process = args.GetRequiredOption("process-name");
        var flow = Parse<ControlWorkflow>(File.ReadAllText(args.GetRequiredOption("file")));
        var parameters = args.GetOption("parameters") is string file
            ? Parse<Dictionary<string, string>>(File.ReadAllText(file)) : new();
        var requests = flow.Bind(handle, mode, parameters);
        bool Allow(string actual) => actual.Equals(process, StringComparison.OrdinalIgnoreCase);
        var owner = AppInventory.Owner(handle, Allow);
        using var cancellation = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e) {
            e.Cancel = true;
            cancellation.Cancel();
        }
        Console.CancelKeyPress += Cancel;
        try {
            var report = Execute(requests, Allow, owner.ProcessId, cancellation.Token);
            OutputFormatter.WriteJson(report);
            return report.Status is "verified" or "preview" ? 0 : 1;
        } finally {
            Console.CancelKeyPress -= Cancel;
        }
    }
}

internal sealed record WorkflowRun(string Status, List<DesktopControlActionResult> Steps);
