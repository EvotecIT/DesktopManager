using System;
using System.IO;
using System.Text.Json;

namespace DesktopManager.Cli;

internal static partial class DesktopOperations {
    internal static ScreenshotResult ObserveWindow(WindowSelectionCriteria criteria, string? outputPath,
        string? observationFile = null, DesktopClickSession? session = null) {
        return ExecuteCore(() => {
            if (criteria.All) {
                throw new CommandLineException("An observation requires a single window.");
            }
            WindowClickObservation observation = (session ?? new DesktopClickSession()).CaptureObservation(CreateWindowQuery(criteria));
            ScreenshotResult result = observationFile == null
                ? SaveObservationImage(observation, DesktopStateStore.ResolveCapturePath("observed-window", outputPath))
                : WriteObservation(observationFile, observation, outputPath);
            session?.Remember(observation.Baseline);
            result.ObservationId = observation.ObservationId;
            result.CapturedAtUtc = observation.CapturedAtUtc;
            result.Dpi = observation.Dpi;
            return result;
        });
    }

    internal static ScreenshotResult WriteObservation(string path, WindowClickObservation observation, string? outputPath) {
        string image = DesktopStateStore.ResolveCapturePath("observed-window", outputPath);
        path = Path.GetFullPath(path);
        if (string.Equals(image, path, StringComparison.OrdinalIgnoreCase)) {
            throw new CommandLineException("Use separate paths for the observation file and the PNG.");
        }

        // Reserve the reference before touching the PNG. An existing reference owns its original image.
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try {
            using (stream) {
                JsonSerializer.Serialize(stream, observation.Baseline);
                stream.Flush();
                return SaveObservationImage(observation, image);
            }
        } catch {
            File.Delete(path);
            throw;
        }
    }

    private static ScreenshotResult SaveObservationImage(WindowClickObservation observation, string path) {
        observation.SavePng(path);
        return DescribeScreenshot(observation.Capture, path);
    }

    internal static ClickBaseline ReadObservation(string path) {
        try {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is > 0 and <= 1048576 && JsonSerializer.Deserialize<ClickBaseline>(stream) is { IsValid: true } baseline) {
                return baseline;
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) {
            throw new CommandLineException($"Could not read the window observation: {ex.Message}");
        }
        throw new CommandLineException("Invalid or oversized window observation.");
    }

    internal static WindowClickResult ClickObservedPoint(WindowSelectionCriteria criteria, string? id, string? file,
        int? x, int? y, string? button, string? mode, bool conflictingOptions, DesktopClickSession? session = null) {
        if (criteria.All || conflictingOptions || !x.HasValue || !y.HasValue || string.IsNullOrWhiteSpace(id)) {
            throw new CommandLineException("Guarded clicks require an observation ID and integer x/y in the full window screenshot. Do not combine with other targets, activation, client coordinates, verification or artifacts.");
        }
        WindowClickMode policy = mode?.ToLowerInvariant() switch {
            null or "preview" => WindowClickMode.Preview,
            "foreground" => WindowClickMode.Foreground,
            "background" => WindowClickMode.Background,
            _ => throw new CommandLineException("Use preview, foreground or background for the click mode.")
        };
        session ??= new DesktopClickSession();
        if (file != null) {
            session.Remember(ReadObservation(file));
        }
        return ExecuteCore(() => session.Click(CreateWindowQuery(criteria), id, x.Value, y.Value, policy, ParseMouseButton(button)));
    }
}
