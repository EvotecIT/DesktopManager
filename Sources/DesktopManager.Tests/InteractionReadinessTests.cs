using System;
using System.Windows.Forms;
#if NET10_0_OR_GREATER
using System.Text.Json;
using DesktopManager.Cli;
#endif

namespace DesktopManager.Tests;

[TestClass]
[DoNotParallelize]
public class InteractionReadinessTests {
    [TestMethod]
    [TestCategory("UITest")]
    public void ReadinessIdentifiesTheWindowAndReportsWhyItCannotReceiveInput() {
        TestHelper.RequireOwnedWindowUiTests();
        var editor = new TextBox { Text = "unchanged" };
        using var harness = WinFormsWindowHarness.Create("Readiness", form => form.Controls.Add(editor));
        var service = new DesktopAutomationService();
        var handle = harness.Window.Handle;

        Assert.AreEqual("window-unavailable", service.DiagnoseInteraction(editor.Handle).Reason);
        harness.Form.Enabled = false;
        var report = service.DiagnoseInteraction(handle);
        Assert.IsFalse(report.Ready);
        Assert.AreEqual("window-disabled", report.Reason);
        Assert.IsFalse(string.IsNullOrWhiteSpace(report.Recommendation));
#if NET10_0_OR_GREATER
        var policy = new McpSafetyPolicy(false, false, false, deniedProcessPatterns: new[] { "*" });
        var args = JsonSerializer.SerializeToElement(new { windowHandle = handle.ToString() });
        Assert.IsFalse(McpCatalog.TryCallTool("diagnose_interaction", args, out _, out var error, policy: policy));
        Assert.AreEqual("process-blocked", error);
#endif
        harness.Form.Hide();
        Assert.AreEqual("window-hidden", service.DiagnoseInteraction(handle).Reason);
        Assert.AreEqual("unchanged", editor.Text);
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void ForegroundRefusalLeavesTheEditorIntactAndBackgroundStillWorks() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new TextBox { Text = "original" };
        using var harness = WinFormsWindowHarness.Create("Inactive editor", form => form.Controls.Add(editor));
        var service = new DesktopAutomationService();
        var request = new DesktopControlActionRequest {
            WindowHandle = harness.Window.Handle, ControlHandle = editor.Handle, Action = DesktopControlAction.SetText,
            Mode = DesktopInteractionMode.Foreground, Text = "updated", ExpectedText = "updated"
        };
        var report = service.DiagnoseInteraction(request.WindowHandle);
        if (report.Reason != "foreground-required") {
            Assert.Inconclusive("This test requires an inactive window.");
        }
        var result = service.PerformControlAction(request);
        Assert.AreEqual("interrupted", result.Outcome);
        Assert.AreEqual(report.Reason, result.InterruptionReason);
        Assert.AreEqual(false, result.Applied);
        Assert.AreEqual("original", editor.Text);
        request.Mode = DesktopInteractionMode.Background;
        Assert.IsTrue(service.PerformControlAction(request).Verified);
        Assert.AreEqual("updated", editor.Text);
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void InterruptedSequenceReleasesModifiersAndSkipsPendingText() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new MessageEditor { Text = "intact" };
        using var harness = WinFormsWindowHarness.Create("Interrupted keys", form => form.Controls.Add(editor));
        var target = new WindowControlInfo { Handle = editor.Handle };
        Assert.ThrowsExactly<OperationCanceledException>(() => WindowControlService.SendKeysCore(
            target, new[] { VirtualKey.VK_CONTROL, VirtualKey.VK_A }, () => {
                if (editor.KeyDownCount != 0) {
                    throw new OperationCanceledException();
                }
            }));
        Assert.AreEqual(1, editor.KeyDownCount);
        Assert.AreEqual(1, editor.KeyUpCount);

        editor.SelectedByMessage = false;
        Assert.ThrowsExactly<OperationCanceledException>(() => WindowControlService.SendKeysCore(
            target, new[] { VirtualKey.VK_A }, () => {
                if (editor.SelectedByMessage) {
                    throw new OperationCanceledException();
                }
            }));
        Assert.AreEqual("intact", editor.Text);

        // Losing the recipient makes both cleanup key-ups fail. The caller
        // still needs the original reason the chord was interrupted.
        var interruption = new OperationCanceledException("focus lost");
        bool releaseFailed = false;
        int previousDowns = editor.KeyDownCount;
        var thrown = Assert.ThrowsExactly<OperationCanceledException>(() => WindowControlService.SendKeysCore(
            target, new[] { VirtualKey.VK_CONTROL, VirtualKey.VK_SHIFT, VirtualKey.VK_A }, () => {
                if (editor.KeyDownCount == previousDowns + 2) {
                    editor.Dispose();
                    throw interruption;
                }
            }, onModifierReleaseFailure: () => releaseFailed = true));
        Assert.AreSame(interruption, thrown);
        Assert.IsTrue(releaseFailed);
    }

    private sealed class MessageEditor : TextBox {
        internal int KeyDownCount;
        internal int KeyUpCount;
        internal bool SelectedByMessage;

        protected override void WndProc(ref Message message) {
            switch (unchecked((uint)message.Msg)) {
                case MonitorNativeMethods.WM_KEYDOWN:
                    KeyDownCount++;
                    break;
                case MonitorNativeMethods.WM_KEYUP:
                    KeyUpCount++;
                    break;
                case MonitorNativeMethods.EM_SETSEL:
                    SelectedByMessage = true;
                    break;
            }
            base.WndProc(ref message);
        }
    }

#if NET10_0_OR_GREATER
    [TestMethod]
    public void DiagnosisIsReadOnlyAndRejectsAmbiguousHandles() {
        const string tool = "diagnose_interaction";
        using var duplicate = JsonDocument.Parse("""{"windowHandle":"1","windowHandle":"2"}""");
        Assert.IsTrue(McpCatalog.IsKnownTool(tool));
        Assert.IsFalse(McpCatalog.IsMutatingTool(tool));
        Assert.IsFalse(McpCatalog.TryCallTool(tool, duplicate.RootElement, out _, out var error));
        StringAssert.Contains(error, "once");
        var args = CommandLineArguments.Parse(new[] { "window", "doctor", "--handle", "1", "--handle", "2" });
        Assert.ThrowsExactly<CommandLineException>(() => WindowCommands.Run("doctor", args));
    }
#endif
}
