using System;
using System.Threading;
using System.Windows.Forms;
#if NET10_0_OR_GREATER
using System.Text.Json;
using DesktopManager.Cli;
#endif

namespace DesktopManager.Tests;

[TestClass]
public class VerifiedControlActionTests {
    [TestMethod]
    public void TextProofRequiresCompleteReadableExactStateAndAllOtherExpectations() {
        var request = new DesktopControlActionRequest { ExpectedText = "Saved", ExpectedChecked = false, ExpectedEnabled = true };
        var observation = new DesktopControlObservation {
            Source = "win32", IsPassword = false, IsChecked = false, IsEnabled = true,
            Capabilities = { CanReadText = true }, Text = { IsComplete = true, Value = "Not Saved" }
        };
        Assert.IsFalse(request.Matches(observation));
        observation.Text.Value = "saved";
        Assert.IsFalse(request.Matches(observation));
        observation.Text.Value = "Saved";
        Assert.IsTrue(request.Matches(observation));
        observation.IsChecked = null;
        Assert.IsFalse(request.Matches(observation));
        observation.IsChecked = false;
        observation.IsEnabled = false;
        Assert.IsFalse(request.Matches(observation));
        observation.IsEnabled = true;
        observation.Text.IsComplete = false;
        Assert.IsFalse(request.Matches(observation));
        observation.Text.IsComplete = true;
        observation.IsPassword = null;
        Assert.IsFalse(request.Matches(observation));
        observation.IsPassword = false;
        observation.Text.Value = request.ExpectedText = "";
        observation.Capabilities.CanReadText = false;
        Assert.IsFalse(request.Matches(observation));
        observation.Capabilities.CanReadText = true;
        Assert.IsTrue(request.Matches(observation));
    }

    [TestMethod]
    public void ATimeoutCannotSupplyFreshEnabledStateAndAnEmbeddedOwnerCannotReplaceTheTarget() {
        var request = new DesktopControlActionRequest { ExpectedEnabled = true };
        var evidence = new DesktopControlObservation { Source = "uia.timeout", IsEnabled = true };
        Assert.IsFalse(request.CanVerify(evidence));
        Assert.IsFalse(request.Matches(evidence));
        evidence.Source = "uia";
        Assert.IsTrue(request.Matches(evidence));

        var target = new WindowControlInfo { ActionProcessId = 12, AutomationId = "Save", RuntimeId = "4.5" };
        var candidate = new WindowControlInfo { ActionProcessId = 13, AutomationId = "Save", RuntimeId = "4.5" };
        Assert.IsFalse(UiAutomationControlService.MatchesActionIdentity(target, candidate));
        candidate.ActionProcessId = 12;
        Assert.IsTrue(UiAutomationControlService.MatchesActionIdentity(target, candidate));
        candidate.RuntimeId = "4.6";
        Assert.IsFalse(UiAutomationControlService.MatchesActionIdentity(target, candidate));
    }

    [TestMethod]
    public void ConflictingSelectorsAndIncompleteActionsFailBeforeDesktopLookup() {
        var automation = new DesktopAutomationService();
        var request = new DesktopControlActionRequest {
            WindowHandle = new IntPtr(1), ControlHandle = new IntPtr(2), Mode = DesktopInteractionMode.Background,
            Action = DesktopControlAction.Invoke
        };
        void Refused(string reason) {
            var result = automation.PerformControlAction(request);
            Assert.AreEqual(reason, result.Reason);
            Assert.AreEqual(false, result.Applied);
            Assert.IsFalse(result.Success);
        }
        Refused("missing-expectation");
        request.ExpectedEnabled = false;
        request.AutomationId = "button";
        Refused("invalid-selector");
        request.AutomationId = null;
        request.ResultAutomationId = "Result*";
        Refused("invalid-selector");
        request.ResultAutomationId = "Result";
        request.ResultHandle = new IntPtr(3);
        Refused("invalid-selector");
        request.ResultHandle = IntPtr.Zero;
        request.Text = "unexpected";
        Refused("invalid-action");
        request.Action = DesktopControlAction.SendKeys;
        request.Text = null;
        Refused("invalid-action");
        request.Keys = new[] { VirtualKey.VK_A };
        request.TimeoutMilliseconds = 0;
        Refused("invalid-policy");
        request.TimeoutMilliseconds = 100;
        request.Mode = (DesktopInteractionMode)99;
        Refused("invalid-policy");
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void OneInvocationRequiresFreshEvidenceAndNeverRetriesOnTimeout() {
        TestHelper.RequireOwnedWindowMutationTests();
        int calls = 0;
        Button? save = null;
        Label? status = null;
        using var harness = WinFormsWindowHarness.Create("DesktopManager Save", form => {
            save = new Button { Text = "Save" };
            var label = new Label { Text = "Not Saved", Top = 60 };
            status = label;
            save.Click += (_, _) => {
                Interlocked.Increment(ref calls);
                label.Text = "Saved";
            };
            form.Controls.AddRange(new Control[] { save, label });
        });
        var automation = new DesktopAutomationService();
        var request = new DesktopControlActionRequest {
            WindowHandle = harness.Window.Handle, ControlHandle = save!.Handle,
            Action = DesktopControlAction.Invoke, ResultHandle = status!.Handle, ExpectedText = "Saved"
        };
        var preview = automation.PerformControlAction(request);
        Assert.AreEqual("preview", preview.Outcome);
        Assert.IsFalse(preview.Verified);
        Assert.AreEqual(0, calls);
        request.Mode = DesktopInteractionMode.Background;
        var response = automation.PerformControlAction(request);
        Assert.IsTrue(response.Verified, response.Reason);
        Assert.AreEqual(true, response.Applied);
        Assert.AreEqual("expected-state-already-present", automation.PerformControlAction(request).Reason);
        Assert.AreEqual(1, calls);
        request.ExpectedText = "Pending";
        request.TimeoutMilliseconds = 200;
        var timeout = automation.PerformControlAction(request);
        Assert.AreEqual("timeout", timeout.Reason);
        Assert.AreEqual(true, timeout.Applied);
        Assert.IsFalse(timeout.Success);
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void NormalizingEditorReceivesOneWriteAndDuplicateIdPreventsAnother() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new RejectableTextBox { Name = "ActionEditor", Text = "before" };
        using var harness = WinFormsWindowHarness.Create("DesktopManager Normalizing Editor", form => form.Controls.Add(editor));
        int changes = 0;
        editor.TextChanged += (_, _) => {
            changes++;
            if (editor.Text == "draft") {
                editor.Text = "DRAFT";
            }
        };
        var service = new DesktopAutomationService();
        var request = new DesktopControlActionRequest {
            WindowHandle = harness.Window.Handle, ControlHandle = editor.Handle, Action = DesktopControlAction.SetText,
            Mode = DesktopInteractionMode.Background, Text = "draft", ExpectedText = "DRAFT"
        };
        var result = service.PerformControlAction(request);
        Assert.IsTrue(result.Verified, result.Reason);
        Assert.AreEqual(2, changes, "One input change and the editor's normalization are expected.");

        var status = new Label { Text = "Saving", Top = 90 };
        harness.Form.Controls.Add(status);
        editor.OnRead = () => status.Text = "Saved";
        request.ResultHandle = status.Handle;
        request.Text = "unexpected edit";
        request.ExpectedText = "Saved";
        var lateMatch = service.PerformControlAction(request);
        Assert.AreEqual("expected-state-already-present", lateMatch.Reason);
        Assert.AreEqual(false, lateMatch.Applied);
        Assert.IsTrue(lateMatch.MatchedBefore);
        Assert.AreEqual("DRAFT", editor.Text);
        request.ResultHandle = IntPtr.Zero;
        editor.RejectWrites = true;
        request.Text = request.ExpectedText = "rejected edit";
        var refusal = service.PerformControlAction(request);
        Assert.AreEqual("native-edit-rejected", refusal.Reason);
        Assert.AreEqual(false, refusal.Applied);
        Assert.AreEqual("DRAFT", editor.Text);
        editor.RejectWrites = false;

        request.ControlHandle = IntPtr.Zero;
        request.AutomationId = editor.Name;
        request.Mode = DesktopInteractionMode.Preview;
        request.Text = request.ExpectedText = "final";
        Assert.IsTrue(service.PerformControlAction(request).Success);
        harness.Form.Controls.Add(new TextBox { Name = editor.Name, Top = 50 });
        request.Mode = DesktopInteractionMode.Background;
        Assert.AreEqual("target-unavailable", service.PerformControlAction(request).Reason);
        Assert.AreEqual(2, changes);
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void EditingDuringTheFinalStatusReadPreservesTheNewerText() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new RejectableTextBox { Text = "draft" };
        var status = new RejectableTextBox { Text = "saving", Top = 60 };
        using var harness = WinFormsWindowHarness.Create("Concurrent edit", form => {
            form.Controls.Add(editor);
            form.Controls.Add(status);
        });
        editor.OnRead = () => status.OnRead = () => editor.Text = "newer edit";
        var result = new DesktopAutomationService().PerformControlAction(new DesktopControlActionRequest {
            WindowHandle = harness.Window.Handle, ControlHandle = editor.Handle, ResultHandle = status.Handle,
            Mode = DesktopInteractionMode.Background, Action = DesktopControlAction.SetText,
            Text = "replacement", ExpectedText = "saved"
        });

        Assert.AreEqual("content-changed", result.Reason);
        Assert.AreEqual(false, result.Applied);
        Assert.AreEqual("newer edit", editor.Text);
    }

    private sealed class RejectableTextBox : TextBox {
        internal bool RejectWrites;
        internal Action? OnRead;

        protected override void WndProc(ref Message message) {
            if (message.Msg == MonitorNativeMethods.WM_GETTEXT && OnRead != null) {
                var onRead = OnRead;
                OnRead = null;
                onRead();
            }
            if (RejectWrites && message.Msg == MonitorNativeMethods.WM_SETTEXT) {
                message.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref message);
        }
    }

#if NET10_0_OR_GREATER
    [TestMethod]
    public void McpEnforcesModePermissionsAndKeepsRefusalsFreeOfActionText() {
        const string tool = "perform_control_action";
        var preview = JsonSerializer.SerializeToElement(new { action = "set-text", windowHandle = "1", handle = "2", text = "private-content" });
        var background = JsonSerializer.SerializeToElement(new { mode = "Background" });
        var foreground = JsonSerializer.SerializeToElement(new { mode = "Foreground" });
        foreach (bool mutations in new[] { true, false }) {
            foreach (bool input in new[] { true, false }) {
                var policy = new McpSafetyPolicy(mutations, input, false);
                Assert.AreEqual(McpToolSafetyDecisionKind.Allow, policy.EvaluateToolCall(tool, preview).Kind);
                Assert.AreEqual(mutations ? McpToolSafetyDecisionKind.Allow : McpToolSafetyDecisionKind.Deny,
                    policy.EvaluateToolCall(tool, background).Kind);
                Assert.AreEqual(mutations && input ? McpToolSafetyDecisionKind.Allow : McpToolSafetyDecisionKind.Deny,
                    policy.EvaluateToolCall(tool, foreground).Kind);
            }
        }
        Assert.AreEqual(McpToolSafetyDecisionKind.DryRun, new McpSafetyPolicy(true, true, true).EvaluateToolCall(tool, foreground).Kind);
        Assert.AreEqual(McpToolSafetyDecisionKind.Deny, new McpSafetyPolicy(true, true, false, new[] { "editor" }).EvaluateToolCall(tool, preview).Kind);
        Assert.IsFalse(McpCatalog.TryCallTool(tool, preview, out object response, out string? reason));
        Assert.AreEqual("missing-expectation", reason);
        Assert.IsFalse(JsonSerializer.Serialize(response).Contains("private-content"));
        using var duplicate = JsonDocument.Parse("""{"mode":"background","mode":"preview"}""");
        Assert.IsFalse(McpCatalog.TryCallTool(tool, duplicate.RootElement, out _, out string? invalid));
        StringAssert.Contains(invalid, "mode");
    }

    [TestMethod]
    public void CliRejectsMissingValuesOrAmbiguousPolicyBeforeResolution() {
        foreach (string tail in new[] { "--mode preview --mode background", "--expected-text", "--result-handl 15", "--text --json" }) {
            var args = CommandLineArguments.Parse(("control perform --action invoke --window-handle 1 --handle 2 " + tail).Split(' '));
            Assert.ThrowsExactly<CommandLineException>(() => ControlCommands.Run("perform", args));
        }
    }
#endif
}
