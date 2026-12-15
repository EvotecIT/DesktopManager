using System;
using System.Drawing;
#if NET10_0_OR_GREATER
using System.IO;
using System.Text.Json;
using DesktopManager.Cli;
#endif

namespace DesktopManager.Tests;

[TestClass]
public class ObservedWindowClickTests {
    private static ClickBaseline Record(DesktopFrame frame) {
        var baseline = new ClickBaseline {
            Handle = 123, ProcessId = 12, ThreadId = 7, ProcessStartUtcTicks = 99,
            Bounds = new Rectangle(-320, 45, frame.Width, frame.Height), Dpi = 144, CapturedAtUtc = DateTime.UtcNow
        };
        baseline.Record(frame);
        return baseline;
    }

    [TestMethod]
    public void PointAcrossTileBoundaryRejectsNearbyChangesButIgnoresDistantUpdates() {
        var pixels = new byte[259 * 130 * 4];
        var frame = new DesktopFrame(259, 130, pixels);
        var baseline = Record(frame);
        pixels[pixels.Length - 2] = 123;
        Assert.IsTrue(baseline.Matches(frame, 63, 63));
        Assert.IsFalse(baseline.Matches(frame, 258, 129));
        pixels[4 * (64 * 259 + 64)] = 1;
        Assert.IsFalse(baseline.Matches(frame, 63, 63));
    }

    [TestMethod]
    public void SameHandleRequiresSameProcessInstanceGeometryAndDpi() {
        var frame = new DesktopFrame(2, 1, new byte[8]);
        var prior = Record(frame);
        var current = Record(frame);
        current.ProcessStartUtcTicks++;
        Assert.AreEqual("window-changed", prior.CompareWindow(current));
        current.ProcessStartUtcTicks--;
        current.Dpi = 96;
        Assert.AreEqual("geometry-changed", prior.CompareWindow(current));
        current.Dpi = 144;
        current.Bounds = new Rectangle(-319, 45, 2, 1);
        Assert.AreEqual("geometry-changed", prior.CompareWindow(current));
    }

    [TestMethod]
    public void ExpiredEvictedAndOutOfBoundsReferencesNeverFallBackToInput() {
        var session = new DesktopClickSession();
        var query = new WindowQueryOptions();
        var frame = new DesktopFrame(2, 1, new byte[8]);
        var first = Record(frame);
        first.CapturedAtUtc = DateTime.UtcNow.AddSeconds(-31);
        session.Remember(first);
        Assert.AreEqual("observation-expired", session.Click(query, first.Id, 0, 0).Reason);
        for (int i = 0; i < 8; i++) {
            session.Remember(Record(frame));
        }
        Assert.AreEqual("observation-unknown", session.Click(query, first.Id, 0, 0).Reason);
        var recent = Record(frame);
        session.Remember(recent);
        var interrupted = session.Click(query, recent.Id, 0, 0, DesktopInteractionMode.Foreground);
        Assert.AreEqual("user-input", interrupted.Reason);
        Assert.IsFalse(interrupted.PointerPositioned);
        Assert.AreEqual("outside-window", session.Click(query, recent.Id, 2, 0).Reason);
        WindowClickResult refused = session.Click(query, recent.Id, 0, 0, DesktopInteractionMode.Background);
        Assert.AreEqual("foreground-required", refused.Reason);
        Assert.IsFalse(refused.PointerPositioned);
        Assert.AreEqual(false, refused.Applied);
    }

#if NET10_0_OR_GREATER
    [TestMethod]
    public void CliObservationRoundTripPreservesTargetBindingAndRefusesMalformedData() {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try {
            var frame = new DesktopFrame(7, 5, new byte[140]);
            ClickBaseline baseline = Record(frame);
            baseline.LastInputTick = 123;
            var observation = new WindowClickObservation(new DesktopCapture { Frame = frame }, baseline);
            DesktopOperations.WriteObservation(path, observation, path + ".png");
            ClickBaseline restored = DesktopOperations.ReadObservation(path);
            Assert.AreEqual(baseline.Id, restored.Id);
            Assert.AreEqual(123u, restored.LastInputTick);
            Assert.IsNull(restored.CompareWindow(baseline));
            Assert.IsTrue(restored.Matches(frame, 0, 0));
            File.WriteAllText(path + ".png", "original");
            Assert.ThrowsExactly<IOException>(() => DesktopOperations.WriteObservation(path, observation, path + ".png"));
            Assert.ThrowsExactly<IOException>(() => DesktopOperations.WriteObservation(path + ".second", observation, path + ".png"));
            Assert.IsFalse(File.Exists(path + ".second"));
            Assert.AreEqual("original", File.ReadAllText(path + ".png"));
            Assert.ThrowsExactly<CommandLineException>(() => DesktopOperations.WriteObservation(path + ".png", observation, path + ".jpg"));
            var click = DesktopOperations.ClickObservedPoint(new WindowSelectionCriteria(), "different", path, 0, 0, null, null, false);
            Assert.AreEqual("observation-unknown", click.Reason);
            File.WriteAllText(path, "{}");
            Assert.ThrowsExactly<CommandLineException>(() => DesktopOperations.ReadObservation(path));
        } finally {
            File.Delete(path);
            File.Delete(path + ".png");
            File.Delete(path + ".second");
        }
    }

    [TestMethod]
    public void CliClickRefusesMisplacedPreviewBeforeLegacyResolution() {
        var args = CommandLineArguments.Parse(new[] { "window", "click", "--handle", "invalid", "--x", "1", "--y", "2", "-mode", "preview" });
        var error = Assert.ThrowsExactly<CommandLineException>(() => WindowCommands.Run("click", args));
        StringAssert.Contains(error.Message, "positional");
    }

    [TestMethod]
    public void McpChecksActualProcessInAdditionToTheSelectors() {
        var policy = new McpSafetyPolicy(true, true, false, new[] { "editor" }, new[] { "*-blocked" });
        var session = new DesktopClickSession(policy.AllowsObservedProcess);
        var baseline = Record(new DesktopFrame(1, 1, new byte[4]));
        baseline.ProcessName = "editor-helper";
        session.Remember(baseline);
        var arguments = JsonSerializer.SerializeToElement(new {
            observationId = baseline.Id, mode = "foreground", processName = "editor", x = 0, y = 0
        });
        Assert.AreEqual(McpToolSafetyDecisionKind.Allow, policy.EvaluateToolCall("click_window_point", arguments).Kind);
        Assert.IsFalse(McpCatalog.TryCallTool("click_window_point", arguments, out _, out string? reason, session));
        Assert.AreEqual("process-blocked", reason);
        Assert.IsTrue(policy.AllowsObservedProcess("Editor"));
        Assert.IsFalse(new McpSafetyPolicy(true, true, false, new[] { "editor*" }, new[] { "*-blocked" }).AllowsObservedProcess("editor-blocked"));
    }

    [TestMethod]
    public void McpRequiresBothPermissionsForGuardedPhysicalInputAndReturnsStructuredRefusals() {
        const string tool = "click_window_point";
        using var request = JsonDocument.Parse("""{"observationId":"unknown","mode":"Foreground","x":1,"y":1}""");
        JsonElement args = request.RootElement;
        foreach (bool mutations in new[] { false, true }) {
            foreach (bool input in new[] { false, true }) {
                var policy = new McpSafetyPolicy(mutations, input, false);
                Assert.AreEqual(mutations && input ? McpToolSafetyDecisionKind.Allow : McpToolSafetyDecisionKind.Deny,
                    policy.EvaluateToolCall(tool, args).Kind);
            }
        }
        Assert.AreEqual(McpToolSafetyDecisionKind.DryRun, new McpSafetyPolicy(true, true, true).EvaluateToolCall(tool, args).Kind);
        using var preview = JsonDocument.Parse("""{"observationId":"unknown","x":1,"y":1}""");
        Assert.AreEqual(McpToolSafetyDecisionKind.Allow, new McpSafetyPolicy(false, false, false).EvaluateToolCall(tool, preview.RootElement).Kind);
        Assert.IsFalse(McpCatalog.TryCallTool(tool, preview.RootElement, out object response, out string? reason));
        Assert.AreEqual("observation-unknown", reason);
        Assert.AreEqual(false, ((WindowClickResult)response).Applied);
        using var mixed = JsonDocument.Parse("""{"observationId":"unknown","x":1,"y":1,"targetName":"other"}""");
        Assert.IsFalse(McpCatalog.TryCallTool(tool, mixed.RootElement, out _, out string? invalid));
        StringAssert.Contains(invalid, "Guarded clicks");
        using var misspelled = JsonDocument.Parse("""{"ObservationId":"unknown","x":1,"y":1,"processId":-1}""");
        Assert.IsFalse(McpCatalog.TryCallTool(tool, misspelled.RootElement, out _, out string? badKey));
        StringAssert.Contains(badKey, "ObservationId");
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void ObservedApplyPointPreviewsWithoutInputThenDispatchesToOwnedApp() {
        TestHelper.RequireForegroundWindowUiTests();
        TestHelper.RequireExternalDesktopApplicationTests();
        using var app = DesktopManagerTestAppSession.Start("observed-apply");
        var ready = app.WaitForStatus(s => s.IsForegroundWindow && s.ApplyButtonBounds.Width > 0, 5000, "Test app must be foreground.");
        var session = new DesktopClickSession();
        var query = app.CreateWindowQuery();
        var before = MouseInputService.GetState();
        var observed = session.Observe(query);
        var bounds = observed.Capture.CapturedScreenBounds!.Value;
        int x = ready.ApplyButtonBounds.Left - bounds.Left + ready.ApplyButtonBounds.Width / 2;
        int y = ready.ApplyButtonBounds.Top - bounds.Top + ready.ApplyButtonBounds.Height / 2;
        Assert.AreEqual("preview", session.Click(query, observed.ObservationId, x, y).Outcome);
        Assert.AreEqual("unsupported", session.Click(query, observed.ObservationId, x, y, DesktopInteractionMode.Background).Outcome);
        var after = MouseInputService.GetState();
        Assert.AreEqual((before.X, before.Y), (after.X, after.Y));
        Assert.AreEqual(ready.BasicActionStatus, app.ReadStatus().BasicActionStatus);
        var result = session.Click(query, observed.ObservationId, x, y, DesktopInteractionMode.Foreground);
        Assert.AreEqual("dispatched", result.Outcome, result.Reason);
        app.WaitForStatus(s => s.BasicActionStatus.StartsWith("Applied option", StringComparison.Ordinal), 5000, "Apply did not run.");
    }
#endif
}
