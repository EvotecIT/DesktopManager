#if NET10_0_OR_GREATER
using DesktopManager.App.Core;
using System.Linq;

namespace DesktopManager.Tests;

[TestClass]
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.10240.0")]
public sealed class DisplayRecoveryTests {
    private static DisplayAreaSnapshot Area(int number) {
        int left = (number - 2) * 1920;
        uint dpi = number == 4 ? 144u : 96u;
        return new($"edid:Acme:{number}", number == 2, new(left, 0, left + 1920, 1080), new(left, 0, left + 1920, 1040),
            dpi, dpi, DisplayOrientation.Default);
    }

    private static DisplayArrangement Full() => new(Enumerable.Range(1, 5).Select(Area));
    private static DisplayArrangement Reduced() => new([Area(2)]);

    private static WindowPosition Window(int id, int x) => new() {
        Title = $"Document {id}", ProcessId = 99, ProcessName = "editor", ThreadId = 7, Handle = new IntPtr(id),
        ClassName = "EditorWindow", Left = x, Top = 30, Right = x + 500, Bottom = 400, State = WindowState.Normal
    };

    [TestMethod]
    public void ReorderingIsHarmlessButDpiWorkAreaAndPrimaryArePartOfTheLayout() {
        var original = Full();
        Assert.AreEqual(original.Key, new DisplayArrangement(original.Displays.Reverse()).Key);
        foreach (var alternative in new[] {
            Area(1) with { DpiX = 120 },
            Area(1) with { Work = new(-1920, 0, 0, 1020) },
            Area(1) with { Orientation = DisplayOrientation.Degrees180 },
            Area(1) with { Identity = "edid:Acme:6" }
        }) {
            Assert.AreNotEqual(original.Key, new DisplayArrangement(original.Displays.Skip(1).Prepend(alternative)).Key);
        }
        Assert.AreNotEqual(original.Key, new DisplayArrangement(original.Displays.Select(d => d with { Primary = d == original.Displays[0] })).Key);
        Assert.IsFalse(new DisplayArrangement([Area(1) with { Identity = Area(2).Identity }, Area(2)]).Reliable);
    }

    [TestMethod]
    public void OneDisplayWithSameWindowCountCannotReplaceSavedFiveDisplayFile() {
        string path = Path.GetTempFileName();
        try {
            var layout = new WindowLayout { DisplayLayoutKey = Full().Key, Windows = [Window(1, -1800)] };
            WorkspaceRecoveryService.Write(path, layout);
            string before = File.ReadAllText(path);
            var reduced = new WindowLayout { DisplayLayoutKey = Reduced().Key, Windows = [Window(1, 0)] };
            Assert.IsFalse(WorkspaceRecoveryService.TryWriteAutomatic(path, reduced));
            Assert.AreEqual(before, File.ReadAllText(path));
            Assert.AreEqual(Full().Key, WorkspaceRecoveryService.Read(path).DisplayLayoutKey);
            Assert.IsTrue(WorkspaceRecoveryService.TryWriteAutomatic(path, layout));
        } finally { File.Delete(path); }
    }

    [TestMethod]
    public void OnlyUnchangedDisplacedWindowsFromLostDisplaysAreAutomaticCandidates() {
        var saved = new WindowLayout { DisplayLayoutKey = Full().Key, Windows = [
            Window(1, -1800), Window(2, 2000), Window(3, 4000), Window(4, 6000), Window(5, 500), Window(6, -1600), Window(7, 2100)
        ] };
        var baseline = Enumerable.Range(1, 7).Select(id => Window(id, 100)).ToArray();
        var replacement = Window(4, 100);
        replacement.Handle = new IntPtr(40);
        var maximized = Window(6, 100);
        maximized.State = WindowState.Maximize;
        var plan = DisplayRecoveryPlan.Create(saved, [Window(1, 100), Window(2, 300), Window(3, 4000),
            replacement, Window(5, 100), maximized, Window(8, 100)], Full(), Reduced(), baseline, true);
        CollectionAssert.AreEqual(new[] { "Document 1" }, plan.Where(s => s.Move).Select(s => s.Match.SavedWindow.Title).ToArray());
        Assert.AreEqual("Changed during disconnect", plan[1].Reason);
        Assert.AreEqual("Already correct", plan[2].Reason);
        Assert.AreEqual("Window replaced", plan[3].Reason);
        Assert.AreEqual("Title changed", plan[6].Reason);
        var retry = DisplayRecoveryPlan.Create(saved, [replacement, Window(2, 300)], Full(), Reduced(), baseline, false);
        Assert.IsFalse(retry.Any(s => s.Move));
        Assert.AreEqual(WindowLayoutMatchStatus.Missing, retry[0].Match.Status);
        Assert.ThrowsExactly<InvalidOperationException>(() => DisplayRecoveryPlan.Create(saved, baseline, Reduced(), null, null, false));
    }

    [TestMethod]
    public void StaggeredDisconnectDoesNotRelearnEditsOrReplayAnOldReturn() {
        var full = Full();
        var three = new DisplayArrangement([Area(1), Area(2), Area(3)]);
        var saved = new WindowLayout { DisplayLayoutKey = full.Key, Windows = [Window(1, 6050), Window(2, 2200), Window(3, 4250)] };
        var transition = new DisplayTransition(full, Area(2).Identity, saved);
        transition.Record(three, [Window(1, 150), Window(2, 2200), Window(3, 430)], true, 120);
        // Window 2 could have moved itself before display 3 disappeared, with no keyboard or mouse input.
        WindowPosition[] live = [Window(1, 300), Window(2, 50), Window(3, 430)];
        transition.Record(Reduced(), live, true, 120);
        Assert.IsFalse(transition.Return(three));
        Assert.IsTrue(transition.Return(full));
        Assert.IsTrue(transition.CanAutomate);
        Assert.IsFalse(transition.Return(full));
        var plan = transition.Plan(full, live, automatic: true);
        Assert.IsFalse(plan[0].Move);
        Assert.IsFalse(plan[1].Move);
        Assert.IsTrue(plan[2].Move);
        var manual = transition.Plan(full, live, automatic: false);
        Assert.IsFalse(manual[0].Move);
        Assert.IsTrue(manual[1].Move);
        Assert.IsFalse(transition.Plan(full, [Window(2, 70)], automatic: false)[1].Move);
        transition.Record(three, [Window(2, 2200)], true, 140);
        transition.Record(Reduced(), [Window(2, 90)], true, 160);
        Assert.IsTrue(transition.Return(full));
        Assert.IsFalse(transition.CanAutomate);
        Assert.IsFalse(transition.Plan(full, [Window(2, 90)], automatic: false)[1].Move);
        transition.Record(Reduced(), [Window(1, 400)], false, 200);
        Assert.IsTrue(transition.Return(full));
        Assert.IsFalse(transition.CanAutomate);
        Assert.IsTrue(transition.Plan(full, [Window(1, 400)], automatic: false)[0].Move);
    }

    [TestMethod]
    public void AmbiguousWindowsStayPutEvenInManualRecovery() {
        var saved = new WindowLayout { DisplayLayoutKey = Full().Key, Windows = [Window(1, -1800)] };
        var second = Window(1, 300);
        second.Handle = new IntPtr(3);
        var step = DisplayRecoveryPlan.Create(saved, [Window(1, 50), second], Full(), null, null, false).Single();
        Assert.AreEqual(WindowLayoutMatchStatus.Ambiguous, step.Match.Status);
        Assert.IsFalse(step.Move);
    }

    [TestMethod]
    public void CommandGrammarRequiresOneCompleteActionAndAnExplicitValidNumber() {
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.Place, 3, "Top Right"),
            LocalDesktopCommand.Parse("  MOVE this window TO Monitor three   top right "));
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.Place, null, "Center"), LocalDesktopCommand.Parse("center"));
        foreach (string input in new[] { "move this window", "monitor -1", "monitor 2 left or right", "pause hotkeys\nresume hotkeys", "display 1; quit", "restore" }) {
            Assert.IsNull(LocalDesktopCommand.Parse(input), input);
        }
        var run = DesktopCommandBenchmark.Run();
        Assert.AreEqual(1200, run.Samples);
        Assert.AreEqual(run.Samples, run.Correct);
        Assert.AreEqual(0, run.WrongTargets + run.UnexpectedAccepts);
        Assert.IsTrue(run.MedianMicroseconds >= 0 && run.P95Microseconds >= run.MedianMicroseconds);
    }
}
#endif
