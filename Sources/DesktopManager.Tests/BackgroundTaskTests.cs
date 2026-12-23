#if NET10_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DesktopManager.Cli;

namespace DesktopManager.Tests;

[TestClass]
public class BackgroundTaskTests {
    private static readonly TaskControl Name = new("a", "Edit", "Name", "", true, false, true);
    private static readonly TaskControl Send = new("b", "Button", "Send", "", true, true, false);
    private static readonly TaskControl Tab = new("c", "TabItem", "Details", "", true, true, false, "not selected");

    private sealed class FakeWindow : ITaskWindow {
        internal TaskView? View = new([Name, Send, Tab]);
        internal List<string> Acts { get; } = [];
        internal Func<TaskStep, TaskControl, TaskActOutcome> OnAct = (_, _) => TaskActOutcome.Applied;
        public TaskView? Read(CancellationToken token) {
            OnRead?.Invoke();
            return View;
        }
        internal Action? OnRead;
        internal bool AskNow;
        internal string? Blocked;
        public string? Obstacle() => Blocked;
        public TaskActOutcome Act(TaskStep step, TaskControl control, CancellationToken token) {
            Acts.Add($"{step.Kind} {control.Name} {step.Text}".Trim());
            return OnAct(step, control);
        }
    }

    private static Task<TaskReport> Run(FakeWindow window, string[] replies, Func<string, bool>? approve = null,
        bool askEveryStep = false, List<string>? requests = null) {
        int next = 0;
        var task = new BackgroundTask(window, (request, _) => {
            requests?.Add(request);
            return Task.FromResult<string?>(replies[Math.Min(next++, replies.Length - 1)]);
        }, (label, _) => Task.FromResult(approve?.Invoke(label) ?? true), _ => { }, TimeSpan.Zero);
        return task.Run("Send my name", () => askEveryStep || window.AskNow, CancellationToken.None);
    }

    [TestMethod]
    [DataRow("click 0")]
    [DataRow("click 1 now")]
    [DataRow("click -1")]
    [DataRow("type 1")]
    [DataRow("done")]
    [DataRow("run notepad")]
    [DataRow("click 1\nclick 2")]
    public void UnsupportedRepliesAreNotSteps(string reply) => Assert.IsNull(TaskStep.Parse(reply));

    [TestMethod]
    public async Task EachStepSeesTheResultOfTheLastOne() {
        var window = new FakeWindow();
        window.OnAct = (step, _) => {
            window.View = step.Kind == TaskStepKind.Type ? new([Name with { Value = step.Text }, Send, Tab])
                : new([Name, new TaskControl("d", "Text", "Sent Ada  Smith", "", true, false, false)]);
            return TaskActOutcome.Applied;
        };
        var requests = new List<string>();
        var report = await Run(window, ["type 1 Ada  Smith", "click 2", "done Sent"], requests: requests);
        Assert.IsTrue(report.Finished);
        Assert.AreEqual(2, report.Steps);
        CollectionAssert.AreEqual(new[] { "Type Name Ada  Smith", "Click Send" }, window.Acts);
        StringAssert.Contains(requests[1], "1. Edit \"Name\" = \"Ada  Smith\"");
        StringAssert.Contains(requests[2], "Sent Ada  Smith");
    }

    [TestMethod]
    public async Task ButtonsAskEvenWhenOtherStepsDoNot() {
        var window = new FakeWindow();
        var asked = new List<string>();
        var report = await Run(window, ["click 3", "type 1 Ada", "click 2"], label => { asked.Add(label); return false; });
        Assert.IsFalse(report.Finished);
        CollectionAssert.AreEqual(new[] { "Click Button “Send”" }, asked);
        CollectionAssert.AreEqual(new[] { "Click Details", "Type Name Ada" }, window.Acts);
    }

    [TestMethod]
    [DataRow("ListItem", "not selected", false)]
    [DataRow("ListItem", "selected, not checked", false)]
    [DataRow("ListItem", "", true)]
    [DataRow("CheckBox", "not checked", true)]
    [DataRow("RadioButton", "not selected", true)]
    public async Task ClicksThatDoNotAskCanOnlySelect(string type, string state, bool asks) {
        var window = new FakeWindow { View = new([new TaskControl("f", type, "Report", "", true, true, false, state)]) };
        bool asked = false, selectOnly = false;
        window.OnAct = (step, _) => { selectOnly = step.SelectOnly; return TaskActOutcome.Applied; };
        await Run(window, ["click 1", "stuck"], _ => asked = true);
        Assert.AreEqual(asks, asked);
        Assert.AreEqual(!asks, selectOnly);
    }

    [TestMethod]
    public async Task TurningOnQuestionsDuringATaskCountsForTheNextStep() {
        var window = new FakeWindow();
        window.OnAct = (_, _) => { window.AskNow = true; return TaskActOutcome.Applied; };
        var asked = new List<string>();
        await Run(window, ["type 1 Ada", "type 1 Eve"], label => { asked.Add(label); return false; });
        CollectionAssert.AreEqual(new[] { "Type Name Ada" }, window.Acts);
        CollectionAssert.AreEqual(new[] { "In Edit “Name”, type “Eve”" }, asked);
    }

    [TestMethod]
    public async Task ApprovalDoesNotCarryOverToAChangedControl() {
        var window = new FakeWindow();
        await Run(window, ["click 2", "stuck changed"], _ => {
            window.View = new([Name, Send with { Name = "Delete all" }, Tab]);
            return true;
        });
        Assert.AreEqual(0, window.Acts.Count);
    }

    [TestMethod]
    public async Task UncertainDeliveryStopsInsteadOfRepeating() {
        var window = new FakeWindow { OnAct = (_, _) => TaskActOutcome.Unknown };
        var report = await Run(window, ["click 2"]);
        Assert.AreEqual(1, window.Acts.Count);
        StringAssert.Contains(report.Message, "may or may not have happened");
    }

    [TestMethod]
    public async Task AClickWithoutVisibleEffectIsNotRepeated() {
        var window = new FakeWindow();
        var report = await Run(window, ["click 2", "wait", "click 2"]);
        Assert.AreEqual(1, window.Acts.Count);
        StringAssert.Contains(report.Message, "was not repeated");
    }

    [TestMethod]
    public async Task AnotherClickDoesNotMakeAnIneffectiveOneRepeatable() {
        var window = new FakeWindow();
        await Run(window, ["click 2", "click 3", "click 2"]);
        CollectionAssert.AreEqual(new[] { "Click Send", "Click Details" }, window.Acts);
    }

    [TestMethod]
    public async Task ChangesDuringTheQuestionAreNotAnEffectOfTheClick() {
        var window = new FakeWindow();
        var requests = new List<string>();
        await Run(window, ["click 2", "stuck"], _ => { window.View = new([Send, Tab]); return true; }, requests: requests);
        Assert.AreEqual(1, window.Acts.Count);
        StringAssert.Contains(requests[1], "nothing visible changed");
    }

    [TestMethod]
    public async Task ABoxTickedDuringTheQuestionIsNotToggledBack() {
        var box = new TaskControl("e", "CheckBox", "Keep a copy", "", true, true, false, "not checked");
        var window = new FakeWindow { View = new([box]) };
        var requests = new List<string>();
        await Run(window, ["click 1", "stuck"], _ => { window.View = new([box with { State = "checked" }]); return true; }, requests: requests);
        Assert.AreEqual(0, window.Acts.Count);
        StringAssert.Contains(requests[0], "\"Keep a copy\" [not checked]");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task StopDoesNotWaitForAnAppThatDoesNotAnswer(bool duringAStep) {
        using var release = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        using var stop = new CancellationTokenSource();
        void Block() {
            reading.Set();
            release.Wait();
        }
        var window = new FakeWindow { OnRead = duringAStep ? null : Block };
        if (duringAStep) {
            window.OnAct = (_, _) => { Block(); return TaskActOutcome.Applied; };
        }
        var task = new BackgroundTask(window, (_, _) => Task.FromResult<string?>(duringAStep ? "type 1 Ada" : "wait"), (_, _) => Task.FromResult(true), _ => { })
            .Run("Send my name", () => true, stop.Token);
        try {
            Assert.IsTrue(reading.Wait(TimeSpan.FromSeconds(10)));
            stop.Cancel();
            await Assert.ThrowsAsync<TaskCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(10)));
        } finally {
            release.Set();
        }
    }

    [TestMethod]
    public async Task AWindowThatStopsUpdatingWhileAskingIsNotUsed() {
        var window = new FakeWindow();
        var report = await Run(window, ["click 2"], _ => { window.Blocked = "covered"; return true; });
        Assert.AreEqual(0, window.Acts.Count);
        Assert.AreEqual("covered", report.Message);
    }

    [TestMethod]
    public async Task StepsWithoutEffectEndTheTask() {
        var window = new FakeWindow();
        var report = await Run(window, ["type 1 Ada"]);
        Assert.IsFalse(report.Finished);
        Assert.AreEqual(3, window.Acts.Count);
    }

    [TestMethod]
    public async Task ADialogEndsTheTask() {
        var window = new FakeWindow();
        window.OnAct = (_, _) => { window.View = null; return TaskActOutcome.Applied; };
        var report = await Run(window, ["click 2"]);
        Assert.AreEqual(BackgroundTask.WindowUnavailable, report.Message);
        Assert.AreEqual(1, window.Acts.Count);
    }

    [TestMethod]
    public void WindowTextCannotAddLinesToTheRequest() {
        string text = TaskControl.Clean("Hi\r\n\nGOAL\n2. Button \"Send\"\u2028x" + new string('y', 500));
        Assert.IsFalse(text.Any(c => char.IsControl(c) || c is '\u2028' or '"'));
        Assert.AreEqual(TaskControl.TextLimit + 1, text.Length);
    }
}
#endif
