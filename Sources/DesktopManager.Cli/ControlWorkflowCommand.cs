using System.IO;

namespace DesktopManager.Cli;

internal static class ControlWorkflowCommand {
    internal static int Run(CommandLineArguments args) {
        args.ValidateActionOptions("file", "parameters", "window-handle", "process-name", "mode", "json");
        var mode = DesktopOperations.ParseInteractionMode(args.GetOption("mode"));
        var handle = DesktopHandleParser.Parse(args.GetRequiredOption("window-handle"));
        var process = args.GetRequiredOption("process-name");
        var flow = ControlWorkflow.Parse<ControlWorkflow>(File.ReadAllText(args.GetRequiredOption("file")));
        var parameters = args.GetOption("parameters") is string file
            ? ControlWorkflow.Parse<Dictionary<string, string>>(File.ReadAllText(file)) : new();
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
            var report = ControlWorkflow.Execute(requests, Allow, owner.ProcessId, cancellation.Token);
            OutputFormatter.WriteJson(report);
            return report.Status is "verified" or "preview" ? 0 : 1;
        } finally {
            Console.CancelKeyPress -= Cancel;
        }
    }
}
