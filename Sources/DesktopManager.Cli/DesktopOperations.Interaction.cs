using System;

namespace DesktopManager.Cli;

internal static partial class DesktopOperations {
    internal static int RunInteractionDoctor(CommandLineArguments args) {
        args.ValidateActionOptions("handle", "json");
        var report = DiagnoseInteraction(args.GetRequiredOption("handle"));
        if (args.GetBoolFlag("json")) {
            OutputFormatter.WriteJson(report);
        } else {
            Console.WriteLine($"Foreground: {report.Reason ?? "ready"}. {report.Recommendation}");
        }
        return report.Ready ? 0 : 1;
    }

    internal static DesktopInteractionReadiness DiagnoseInteraction(string window, Func<string, bool>? allowProcess = null) =>
        ExecuteCore(() => new DesktopAutomationService().DiagnoseInteraction(ActionHandle(window), allowProcess));
}
