using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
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
        using var watch = service.WatchControl(selector, 5000, 25, 3).GetEnumerator();
        Assert.IsTrue(watch.MoveNext());
        Assert.AreEqual("resolved", watch.Current.Kind);
        var original = watch.Current.State!;
        editor.Left += 30;
        editor.Width += 20;
        Assert.IsTrue(watch.MoveNext());
        CollectionAssert.Contains(watch.Current.ChangedProperties.ToArray(), "Bounds");
        Assert.IsTrue(watch.Current.State!.Left > original.Left);
        Assert.IsTrue(watch.Current.State.Width > original.Width);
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

        // Simulate Windows reusing the numeric handle between samples. Deliver
        // the real destruction notification while all metadata still matches.
        using var reused = service.WatchControl(selector, 5000, 1000).GetEnumerator();
        Assert.IsTrue(reused.MoveNext());
        Assert.AreEqual("resolved", reused.Current.Kind);
        NotifyWinEvent(MonitorNativeMethods.EVENT_OBJECT_DESTROY, editor.Handle, 0, 0);
        editor.Text = "replacement";
        Assert.IsTrue(reused.MoveNext());
        Assert.AreEqual("target-lost", reused.Current.Reason);
        Assert.IsNull(reused.Current.State);
        Assert.IsFalse(reused.MoveNext());

        using var lost = service.WatchControl(selector, 2000, 25).GetEnumerator();
        Assert.IsTrue(lost.MoveNext());
        editor.Dispose();
        Assert.IsTrue(lost.MoveNext());
        Assert.AreEqual("target-lost", lost.Current.Reason);
        Assert.IsFalse(lost.MoveNext());
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void AutomationIdWatchRejectsDestructionDuringLookupOnlyForTheSelectedControl() {
        TestHelper.RequireOwnedWindowMutationTests();
        var button = new LookupButton { Name = "WatchSave", Text = "Save" };
        var sibling = new Label { Text = "Status", Top = 60 };
        using var harness = WinFormsWindowHarness.Create("Watch lookup", form => {
            form.Controls.Add(button);
            form.Controls.Add(sibling);
        });
        var service = new DesktopAutomationService();
        var selector = new DesktopControlSelector(harness.Window.Handle, automationId: button.Name);
        foreach (bool selected in new[] { false, true }) {
            IntPtr destroyed = selected ? button.Handle : sibling.Handle;
            button.OnQuery = () => NotifyWinEvent(MonitorNativeMethods.EVENT_OBJECT_DESTROY, destroyed, 0, 0);
            using var stream = service.WatchControl(selector).GetEnumerator();
            Assert.IsTrue(stream.MoveNext());
            Assert.IsNull(button.OnQuery, "The provider must query the button during resolution.");
            if (selected) {
                Assert.AreEqual("unavailable", stream.Current.Kind);
                Assert.AreEqual("target-lost", stream.Current.Reason);
                Assert.IsNull(stream.Current.State);
                Assert.IsFalse(stream.MoveNext());
            } else {
                Assert.AreEqual("resolved", stream.Current.Kind, stream.Current.Reason);
                Assert.AreEqual($"0x{button.Handle.ToInt64():X}", stream.Current.State!.Handle);
            }
        }
    }

    private sealed class LookupButton : Button {
        internal Action? OnQuery;

        protected override void WndProc(ref Message message) {
            const int WmGetObject = 0x003D;
            if (message.Msg == WmGetObject && OnQuery != null) {
                var query = OnQuery;
                OnQuery = null;
                query();
            }
            base.WndProc(ref message);
        }
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void DelayedConsumerDistinguishesLossDuringAndAfterTheWatch() {
        TestHelper.RequireOwnedWindowMutationTests();
        var editor = new TextBox();
        using var harness = WinFormsWindowHarness.Create("Delayed watch", form => form.Controls.Add(editor));
        var service = new DesktopAutomationService();
        var selector = new DesktopControlSelector(harness.Window.Handle, editor.Handle);
        using var early = service.WatchControl(selector, 500, 25).GetEnumerator();
        using var late = service.WatchControl(selector, 50, 25).GetEnumerator();
        Assert.IsTrue(late.MoveNext());
        Assert.AreEqual("resolved", late.Current.Kind);
        Thread.Sleep(100);
        Assert.IsTrue(early.MoveNext());
        Assert.AreEqual("resolved", early.Current.Kind);
        NotifyWinEvent(MonitorNativeMethods.EVENT_OBJECT_DESTROY, editor.Handle, 0, 0);
        // Model a pipeline that holds the initial result past both deadlines.
        Thread.Sleep(600);
        Assert.IsTrue(early.MoveNext());
        Assert.AreEqual("target-lost", early.Current.Reason);
        Assert.IsTrue(late.MoveNext());
        Assert.AreEqual("duration", late.Current.Reason);
    }

    [TestMethod]
    [TestCategory("UITest")]
    public void QueuedWindowEventsCannotBeAcknowledgedWhileTheHandlerIsBlocked() {
        TestHelper.RequireOwnedWindowMutationTests();
        using var harness = WinFormsWindowHarness.Create("Delayed event");
        using var entered = new ManualResetEvent(false);
        using var release = new ManualResetEvent(false);
        using var received = new ManualResetEvent(false);
        uint queuedTick = 0;
        var editor = new TextBox();
        harness.Form.Controls.Add(editor);
        IntPtr child = editor.Handle;
        using var watcher = new WindowEventWatcher(WindowEventKinds.Destroyed, false, harness.Window.ProcessId, (_, change) => {
            if (change.Handle == harness.Window.Handle) {
                entered.Set();
                release.WaitOne(3000);
            } else if (change.Handle == child) {
                queuedTick = change.EventTick;
                received.Set();
            }
        });
        Assert.IsTrue(watcher.Synchronize(1000));
        uint deadline;
        try {
            NotifyWinEvent(MonitorNativeMethods.EVENT_OBJECT_DESTROY, harness.Window.Handle, 0, 0);
            Assert.IsTrue(entered.WaitOne(1000));
            NotifyWinEvent(MonitorNativeMethods.EVENT_OBJECT_DESTROY, child, 0, 0);
            deadline = unchecked((uint)Environment.TickCount + 50u);
            Assert.IsFalse(watcher.Synchronize(150));
        } finally {
            release.Set();
        }
        Assert.IsTrue(received.WaitOne(1000));
        Assert.IsTrue(unchecked((int)(queuedTick - deadline)) < 0, "Use generation time even when delivery is late.");
    }

    [DllImport("user32.dll")]
    private static extern void NotifyWinEvent(uint eventType, IntPtr window, int objectId, int childId);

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
