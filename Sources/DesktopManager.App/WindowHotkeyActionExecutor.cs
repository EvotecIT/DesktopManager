using DesktopManager.App.Core;

namespace DesktopManager.App;

internal sealed class WindowHotkeyActionExecutor {
    private readonly global::DesktopManager.WindowPlacementService _placementService = new();

    /// <summary>Stable identities of displays that next and previous step over.</summary>
    internal IReadOnlyCollection<string> SkippedDisplays { get; set; } = Array.Empty<string>();

    public HotkeyExecutionResult Execute(HotkeyFunctionDefinition function, IntPtr targetWindowHandle) {
        if (!string.Equals(function.ActionType, HotkeyActionKinds.ManageWindow, StringComparison.OrdinalIgnoreCase)) {
            throw new InvalidOperationException($"Unsupported action type '{function.ActionType}'.");
        }

        HotkeyExecutionDiagnostic diagnostic = CreateDiagnostic(function, targetWindowHandle);
        try {
            global::DesktopManager.WindowPlacementRequest request = WindowHotkeyPlacementRequestFactory.Create(function.WindowAction, targetWindowHandle);
            IReadOnlyCollection<string> skipped = SkippedDisplays;
            if (skipped.Count > 0 && request.MonitorIndex == null &&
                request.MonitorTarget is global::DesktopManager.WindowMonitorTargetKind.Next or global::DesktopManager.WindowMonitorTargetKind.Previous) {
                request.SkippedMonitorIndexes = new global::DesktopManager.Monitors().GetMonitorTopology(refresh: true).Items
                    .Where(item => skipped.Contains(item.Identity.StableKey, StringComparer.OrdinalIgnoreCase))
                    .Select(item => item.Monitor.Index).ToArray();
            }
            global::DesktopManager.WindowPlacementResult placement = _placementService.Apply(request);

            diagnostic.ResolvedHandle = FormatHandle(placement.ResolvedHandle);
            diagnostic.Attempt = placement.Attempts;
            diagnostic.Verified = placement.Verified;
            foreach (global::DesktopManager.WindowPlacementSnapshot snapshot in placement.Snapshots) {
                diagnostic.AddSnapshot(snapshot);
            }

            string diagnosticPath = TryWriteDiagnostic(diagnostic);
            HotkeyExecutionResult result = new(placement.Window.Title, placement.Window.Handle, placement.Verified, placement.Attempts, diagnosticPath);

            if (!placement.Verified) {
                diagnostic.Error = $"Final geometry was not confirmed for {FormatHandle(placement.Window.Handle)}.";
                TryWriteDiagnostic(diagnostic);
                throw new InvalidOperationException($"“{placement.Window.Title}” moved, but the app did not keep that position.");
            }

            return result;
        } catch (Exception ex) {
            diagnostic.Error = ex.Message;
            TryWriteDiagnostic(diagnostic);
            throw;
        }
    }

    private static string TryWriteDiagnostic(HotkeyExecutionDiagnostic diagnostic) {
        try {
            return HotkeyDiagnosticsWriter.Write(diagnostic);
        } catch {
            // Diagnostics must never hide the original hotkey failure.
            return string.Empty;
        }
    }

    private static HotkeyExecutionDiagnostic CreateDiagnostic(HotkeyFunctionDefinition function, IntPtr targetWindowHandle) {
        return new HotkeyExecutionDiagnostic {
            FunctionName = function.Name,
            Hotkey = function.Hotkey,
            Placement = function.WindowAction.Placement,
            Target = function.WindowAction.Target,
            Monitor = function.WindowAction.Monitor,
            MonitorIndex = function.WindowAction.MonitorIndex,
            RequestedHandle = FormatHandle(targetWindowHandle)
        };
    }

    private static string FormatHandle(IntPtr handle) {
        return handle == IntPtr.Zero ? "0x0" : $"0x{handle.ToInt64():X}";
    }
}
