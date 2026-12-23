using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
#if NET10_0_OR_GREATER
using DesktopManager.Cli;
#endif

namespace DesktopManager.Tests;

[TestClass]
public class AutomationWorkspaceTests {
    [TestMethod]
    public void AutomationProfileRestrictsDiscoveryAndCallsAndDoesNotPromotePreview() {
        using var client = McpTestClient.Start("mcp serve --profile automation --allow-mutations");
        var tools = client.SendRequest(1, "tools/list").GetProperty("tools").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!);
        Assert.IsFalse(tools.ContainsKey("get_clipboard_text"));
        Assert.IsTrue(tools["preview_action"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.IsFalse(tools["run_workflow"].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        var denied = client.SendRequestExpectError(2, "tools/call", new { name = "get_active_window" });
        Assert.AreEqual(-32602, denied.GetProperty("code").GetInt32());
        var invalid = client.CallToolExpectError(3, "preview_action", new { mode = "background" });
        StringAssert.Contains(invalid.GetProperty("message").GetString()!, "only accepts preview");
        var report = client.CallTool(4, "get_session_report", new { });
        Assert.AreEqual(0, report.GetProperty("receipts").GetArrayLength());
        Assert.AreEqual("idle", report.GetProperty("status").GetString());
    }

    [TestMethod]
    public void WorkflowRejectsMalformedLaterStepsBeforeLookingUpTheWindow() {
        using var client = McpTestClient.Start("mcp serve --profile automation");
        var failed = client.CallToolExpectError(1, "run_workflow", new {
            windowHandle = "0x1",
            workflow = new {
                version = 1,
                steps = new object[] {
                    new { action = "invoke", automationId = "Save", expectedEnabled = false },
                    new { action = "set-text", automationId = "Name", textParameter = "input" }
                }
            },
            parameters = new { input = "private" }
        });
        StringAssert.Contains(failed.GetProperty("message").GetString()!, "step 2 (missing-expectation)");
        Assert.IsFalse(failed.GetRawText().Contains("private"));
        var report = client.CallTool(2, "get_session_report", new { });
        Assert.AreEqual("idle", report.GetProperty("status").GetString());
    }

    [TestMethod]
    public void WindowOwnershipExcludesOtherWritersButAllowsPreviewsAndReleasesOnExit() {
        IntPtr window = new(Guid.NewGuid().GetHashCode());
        bool AcquireElsewhere(DesktopInteractionMode mode) {
            bool acquired = false;
            var thread = new Thread(() => {
                using var other = DesktopInteractionLease.TryAcquire(window, mode);
                acquired = other != null;
            });
            thread.Start();
            Assert.IsTrue(thread.Join(3000));
            return acquired;
        }
        DesktopInteractionLease worker;
        using (var lease = DesktopInteractionLease.TryAcquire(window, DesktopInteractionMode.Background)) {
            Assert.IsNotNull(lease);
            worker = lease.Retain();
            Assert.IsTrue(lease.IsRetained);
            Assert.IsFalse(AcquireElsewhere(DesktopInteractionMode.Background));
            Assert.IsFalse(AcquireElsewhere(DesktopInteractionMode.Foreground));
            Assert.IsTrue(AcquireElsewhere(DesktopInteractionMode.Preview));
        }
        // A caller can time out before a provider worker finishes.
        using (worker) {
            Assert.IsFalse(AcquireElsewhere(DesktopInteractionMode.Background));
        }
        Assert.IsTrue(AcquireElsewhere(DesktopInteractionMode.Background));
    }

#if NET10_0_OR_GREATER
    [TestMethod]
    public void BoundWorkflowRedactsValuesInGeneratedPreviewsAndRejectsDuplicateInputs() {
        var workflow = new ControlWorkflow(1, [new ControlStep("Name", "set-text", "input", ExpectedParameter: "input")]);
        var request = workflow.Bind(new IntPtr(1), DesktopInteractionMode.Preview, new() { ["input"] = "private" }).Single();
        Assert.AreEqual("private", request.Text);
        Assert.AreEqual("private", request.ExpectedText);
        for (int language = 0; language < 4; language++) {
            var preview = ActionSnippet.Create(request, language);
            StringAssert.Contains(preview, "REPLACE_INPUT");
            Assert.IsFalse(preview.Contains("private", StringComparison.Ordinal));
        }
        Assert.ThrowsExactly<CommandLineException>(() => ControlWorkflow.Parse<Dictionary<string, string>>(
            """{"input":"one","input":"two"}"""));
    }

    [TestMethod]
    public void OpeningAnInvalidStepFailsBeforeTheEditorReplacesARecording() {
        Assert.ThrowsExactly<CommandLineException>(() => ControlWorkflow.Open("""{"version":1,"steps":[{}]}"""));
        var flow = ControlWorkflow.Open("""
            {"version":1,"steps":[{"automationId":"Name","action":"set-text","textParameter":"newName","expectedParameter":"newName"}]}
            """);
        Assert.AreEqual("newName", flow.Steps.Single().ExpectedParameter);
    }

    [TestMethod]
    public void AssistantOnlyRoutesSingleSupportedCommands() {
        Assert.AreEqual("show history", InspectorAssistant.Parse("Show History\r\n"));
        Assert.ThrowsExactly<CommandLineException>(() => InspectorAssistant.Parse("preview\nrun"));
        Assert.ThrowsExactly<CommandLineException>(() => InspectorAssistant.Parse("perform_action"));
    }
#endif
}
