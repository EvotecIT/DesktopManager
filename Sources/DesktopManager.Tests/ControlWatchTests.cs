using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Windows.Forms;
#if NET10_0_OR_GREATER
using DesktopManager.Cli;
#endif

namespace DesktopManager.Tests;

[TestClass]
public class ControlWatchTests {
    [TestMethod]
    public void ResolutionAndWatchingRejectAmbiguousInputAndOutOfRangeBudgets() {
        var service = new DesktopAutomationService();
        var window = new IntPtr(1);
        foreach (var target in new[] {
            new DesktopControlSelector(window),
            new DesktopControlSelector(window, new IntPtr(2), "Save"),
            new DesktopControlSelector(window, automationId: "Save*")
        }) {
            Assert.AreEqual("invalid-selector", service.ResolveControl(target).Reason);
            Assert.AreEqual("invalid-selector", service.WatchControl(target).Single().Reason);
        }
        var selector = new DesktopControlSelector(window, new IntPtr(2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => service.WatchControl(selector, durationMilliseconds: 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => service.WatchControl(selector, intervalMilliseconds: 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => service.WatchControl(selector, maxChanges: 65));
        var stopped = service.WatchControl(selector, cancellationToken: new CancellationToken(true)).Single();
        Assert.AreEqual("cancelled", stopped.Kind);
        Assert.IsNull(stopped.State);
    }

    [TestMethod]
    public void RestrictedProviderReadOverridesAnEarlierUnrestrictedSample() {
#if NET8_0_OR_GREATER
        var provider = new NativeUiaElementFixture(isPassword: true);
        object element = new UiaElement(provider);
#else
        object element = new { Current = new { IsPassword = true } };
#endif
        var text = new UiAutomationControlService().ReadControlTextObservation(element,
            new Dictionary<string, object>(), new DesktopControlObservationOptions { ExpectedText = "needle" }, new List<string>());
        Assert.AreEqual("uia.password", text.Source);
        Assert.IsFalse(text.IsComplete);
        Assert.AreEqual(string.Empty, text.ContentFingerprint);
        Assert.IsNull(text.ContainsExpected);
        Assert.IsNull(text.ExpectedText);
#if NET8_0_OR_GREATER
        Assert.AreEqual(0, provider.PatternReadCount);
#endif
    }

    [TestMethod]
    public void IncompleteOrRestrictedSamplesCannotClaimTextChanges() {
        var control = new WindowControlInfo();
        var state = new DesktopControlObservation {
            IsPassword = false,
            Capabilities = { CanReadText = true },
            Text = { IsComplete = true, ContentFingerprint = "sensitive fingerprint", Value = "sensitive content" }
        };
        var first = new DesktopControlSnapshot(state, control);
        Assert.IsTrue(first.CanCompareText);
        state.Text.IsComplete = false;
        var partial = new DesktopControlSnapshot(state, control);
        CollectionAssert.AreEqual(new[] { "CanCompareText" }, partial.ChangesSince(first, true).ToArray());
        state.Text.IsComplete = true;
        state.IsPassword = true;
        var restricted = new DesktopControlSnapshot(state, control);
        Assert.IsFalse(restricted.CanCompareText);
        Assert.AreEqual(0, restricted.ChangesSince(partial, true).Count);
        Assert.IsFalse(JsonSerializer.Serialize(first).Contains("sensitive"));
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void WatchEmitsDistinctChangesAndStopsAtTheLimitOrWhenTheTargetIsLost() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new TextBox { Name = "WatchEditor", Text = "before" };
        using var harness = WinFormsWindowHarness.Create("DesktopManager Control Watch", form => form.Controls.Add(editor));
        var service = new DesktopAutomationService();
        var selector = new DesktopControlSelector(harness.Window.Handle, editor.Handle);
        var byId = service.ResolveControl(new DesktopControlSelector(harness.Window.Handle, automationId: editor.Name));
        Assert.AreEqual("resolved", byId.Kind, byId.Reason);
        Assert.AreEqual($"0x{editor.Handle.ToInt64():X}", byId.State!.Handle);
        using var watch = service.WatchControl(selector, 5000, 25, 2).GetEnumerator();
        Assert.IsTrue(watch.MoveNext());
        Assert.AreEqual("resolved", watch.Current.Kind);
        editor.Text = "private value";
        Assert.IsTrue(watch.MoveNext());
        Assert.AreEqual("changed", watch.Current.Kind);
        CollectionAssert.Contains(watch.Current.ChangedProperties.ToArray(), "Text");
        Assert.IsFalse(JsonSerializer.Serialize(watch.Current).Contains(editor.Text));
        editor.Enabled = false;
        Assert.IsTrue(watch.MoveNext());
        CollectionAssert.Contains(watch.Current.ChangedProperties.ToArray(), "IsEnabled");
        Assert.AreEqual(false, watch.Current.State!.IsEnabled);
        Assert.IsTrue(watch.MoveNext());
        Assert.AreEqual("change-limit", watch.Current.Reason);
        Assert.IsFalse(watch.MoveNext());

        var quiet = service.WatchControl(selector, 125, 25).ToArray();
        Assert.AreEqual(2, quiet.Length);
        Assert.AreEqual("duration", quiet[1].Reason);
        using var cancellation = new CancellationTokenSource();
        using var stopped = service.WatchControl(selector, cancellationToken: cancellation.Token).GetEnumerator();
        Assert.IsTrue(stopped.MoveNext());
        cancellation.Cancel();
        Assert.IsTrue(stopped.MoveNext());
        Assert.AreEqual("cancelled", stopped.Current.Kind);

        using var lost = service.WatchControl(selector, 2000, 25).GetEnumerator();
        Assert.IsTrue(lost.MoveNext());
        editor.Dispose();
        Assert.IsTrue(lost.MoveNext());
        Assert.AreEqual("target-lost", lost.Current.Reason);
        Assert.IsFalse(lost.MoveNext());
    }

#if NET10_0_OR_GREATER
    [TestMethod]
    public void McpWatchIsReadOnlyAndRejectsBadPropertiesBeforeReadingControls() {
        var readOnly = new McpSafetyPolicy(false, false, false);
        foreach (var tool in new[] { "resolve_control", "watch_control" }) {
            Assert.IsTrue(McpCatalog.IsKnownTool(tool));
            Assert.IsFalse(McpCatalog.IsMutatingTool(tool));
            var invalid = JsonSerializer.SerializeToElement(new { windowHandle = "1", automationId = "*", handle = "2" });
            Assert.AreEqual(McpToolSafetyDecisionKind.Allow, readOnly.EvaluateToolCall(tool, invalid).Kind);
            Assert.IsFalse(McpCatalog.TryCallTool(tool, invalid, out _, out var reason, policy: readOnly));
            Assert.AreEqual("invalid-selector", reason);
        }
        using var duplicate = JsonDocument.Parse("""{"windowHandle":"1","handle":"2","maxChanges":1,"maxChanges":12}""");
        Assert.IsFalse(McpCatalog.TryCallTool("watch_control", duplicate.RootElement, out _, out var error, policy: readOnly));
        StringAssert.Contains(error, "maxChanges");
        var badMode = CommandLineArguments.Parse(new[] { "control", "watch", "--window-handle", "1", "--handle", "2", "--mode", "foreground" });
        Assert.ThrowsExactly<CommandLineException>(() => ControlCommands.Run("watch", badMode));
    }
#endif
}
