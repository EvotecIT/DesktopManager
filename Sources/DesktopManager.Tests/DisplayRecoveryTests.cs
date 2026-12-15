#if NET10_0_OR_GREATER
using DesktopManager.App.Core;
using System.Linq;

namespace DesktopManager.Tests;

[TestClass]
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.10240.0")]
public sealed class DisplayRecoveryTests {
    [TestMethod]
    public void BackToWorkKeepsExistingShortcutsAndRequiresAStandaloneLocalReview() {
        var saved = CustomCommands.Parse("""{"Back to work":["detect displays","restore displays"]}""");
        CollectionAssert.AreEqual(new[] { "detect displays", "restore displays" }, saved.Steps("back to work"));
        Assert.AreEqual(1, saved.VoicePhrases().Count(p => p.ToLowerInvariant() == "back to work"));
        Assert.AreEqual(DesktopCommandKind.BackToWork, LocalDesktopCommand.Parse("Back  to work")!.Kind);
        Assert.IsNull(DesktopWorkflow.Parse("back to work", true));
        Assert.IsNull(DesktopWorkflow.Parse("back to work | launch paint", false));
        CollectionAssert.Contains(new CustomCommands().VoicePhrases(), "back to work");
    }

    [TestMethod]
    public void NamedProfilesKeepLegacyLayoutsSeparateAndExportOnlySettings() {
        var temp = Directory.CreateTempSubdirectory();
        try {
            var root = temp.FullName;
            var original = WorkspaceProfiles.Load(root);
            Assert.AreEqual(root, original.Active.DirectoryIn(root));
            var displays = Full();
            string path = displays.PathIn(root);
            var layout = new WindowLayout { DisplayLayoutKey = displays.Key, Windows = [Window(1, -1400)] };
            WorkspaceRecoveryService.Write(path, layout);
            new WorkspaceRecoverySettings { RestoreOnStartup = true }.Save(root);
            var clone = original.Duplicate(root, "Editing");
            var directory = clone.Active.DirectoryIn(root);
            Assert.AreEqual("Document 1", WorkspaceRecoveryService.Read(displays.PathIn(directory)).Windows.Single().Title);
            Assert.IsFalse(WorkspaceRecoverySettings.Load(directory).RestoreOnStartup);
            var edited = clone.Update(clone.Active.Recipe.WithRule("Editor", new(false, MissingAppPolicy.LeaveClosed)) with { Name = "Focus" });
            edited.Save(root);
            var loaded = WorkspaceProfiles.Load(root);
            Assert.AreEqual(directory, loaded.Active.DirectoryIn(root));
            var recipe = WorkspaceRecipe.Import(loaded.Active.Recipe.Export());
            Assert.AreEqual("Focus", recipe.Name);
            Assert.AreEqual(new RecoveryPolicy(false, MissingAppPolicy.LeaveClosed), recipe.For("editor"));
            Assert.AreEqual(new RecoveryPolicy(), recipe.For("another"));
            Assert.IsFalse(recipe.Export().Contains("Document 1"));
            Assert.ThrowsExactly<InvalidDataException>(() => loaded.Add(WorkspaceRecipe.Create("focus")));
            Assert.AreEqual(root, loaded.RemoveActive().Active.DirectoryIn(root));
            Assert.IsTrue(WorkspaceRecoverySettings.Load(root).RestoreOnStartup);
            using var held = File.Open(Path.Combine(root, "profiles.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.ThrowsExactly<IOException>(() => loaded.RemoveActive().Save(root));
            Assert.ThrowsExactly<IOException>(() => loaded.Duplicate(root, "Cannot save"));
            Assert.AreEqual(1, Directory.GetDirectories(Path.Combine(root, "Profiles")).Length);
            held.Dispose();
            Assert.AreEqual("Focus", WorkspaceProfiles.Load(root).Active.Recipe.Name);
        } finally { temp.Delete(true); }
    }

    [TestMethod]
    public void LocalAliasesRequireApprovalAndRespectPerAppMissingPolicy() {
        var temp = Directory.CreateTempSubdirectory();
        try {
            string path = Path.Combine(temp.FullName, "Some Editor.exe");
            File.WriteAllText(path, "");
            var catalog = WorkspaceCatalog.Empty.Approve("notes", path);
            catalog.Save(temp.FullName);
            catalog = WorkspaceCatalog.Load(temp.FullName);
            Assert.AreEqual(path, catalog.Find("@notes")!.Executable);
            Assert.ThrowsExactly<InvalidDataException>(() => catalog.Approve("other", path));
            Assert.ThrowsExactly<InvalidDataException>(() => catalog.Approve("bad", path + " /arg"));
            Assert.ThrowsExactly<InvalidDataException>(() => catalog.Approve("bad", @"\\host\share\app.exe"));
            Assert.IsNotNull(DesktopWorkflow.Parse("launch @notes monitor 2 right", false));
            Assert.IsNull(DesktopWorkflow.Parse("launch @notes", true));
            Assert.IsNull(DesktopWorkflow.Parse("launch @notes.exe", false));
            var full = Full();
            var saved = Window(3, -1200);
            saved.ProcessName = "some editor";
            var steps = DisplayRecoveryPlan.Create(new WindowLayout { DisplayLayoutKey = full.Key, Windows = [saved] },
                [], full, null, null, false);
            var recipe = WorkspaceRecipe.Create("Review");
            Assert.AreEqual("@notes", WorkspaceAppRecovery.Candidates(steps, full, catalog, recipe).Single().Key);
            var blocked = recipe.WithRule("Some Editor", new(true, MissingAppPolicy.LeaveClosed));
            Assert.AreEqual(0, WorkspaceAppRecovery.Candidates(steps, full, catalog, blocked).Count);
            Assert.AreEqual(0, WorkspaceAppRecovery.Candidates(steps, full, catalog.Remove("@notes"), recipe).Count);
            Assert.IsTrue(WorkspaceAppRecovery.MatchesLaunch(saved, saved, 99, catalog));
            Assert.IsFalse(WorkspaceAppRecovery.MatchesLaunch(saved, saved, 98, catalog));
            File.Delete(path);
            Assert.AreEqual(path, WorkspaceCatalog.Load(temp.FullName).Find("@notes")!.Executable);
            Assert.IsFalse(WorkspaceApplication.Available(path));
        } finally { temp.Delete(true); }
    }

    [TestMethod]
    public void MissingEditorOffersOneLaunchWithTwoSavedPositionsUntilAnInstanceMatches() {
        var full = Full();
        var left = Window(1, -1400);
        var right = Window(2, 6050);
        left.ProcessName = "Code";
        right.ProcessName = "code";
        var layout = new WindowLayout { DisplayLayoutKey = full.Key, Windows = [left, right, Window(3, 10)] };
        var missing = DisplayRecoveryPlan.Create(layout, [], full, null, null, false);
        var app = WorkspaceAppRecovery.Candidates(missing, full).Single();
        Assert.AreEqual("vscode", app.Key);
        CollectionAssert.AreEquivalent(new[] { left, right }, app.Positions.ToArray());
        var partial = DisplayRecoveryPlan.Create(layout, [left], full, null, null, false);
        Assert.AreEqual(0, WorkspaceAppRecovery.Candidates(partial, full).Count);
        var opened = Window(4, 10);
        opened.ProcessName = "Code";
        Assert.IsTrue(WorkspaceAppRecovery.MatchesLaunch(right, opened, 99));
        Assert.IsFalse(WorkspaceAppRecovery.MatchesLaunch(right, opened, 123));
        opened.ClassName = "Splash";
        Assert.IsFalse(WorkspaceAppRecovery.MatchesLaunch(right, opened, 99));
    }

    [TestMethod]
    public void WorkflowPreservesNamedTargetsAndLegacyShortcutMeanings() {
        var steps = DesktopWorkflow.Parse("place Code monitor 3 left | place code monitor 3 right | launch Edge monitor 5 maximize", true);
        Assert.IsNotNull(steps);
        var saved = CustomCommands.Parse("""{"Launch Paint":"detect displays"}""").WithSteps("Start work", steps);
        var reloaded = CustomCommands.Parse(saved.Serialize());
        Assert.AreEqual("detect displays", reloaded.Lookup("launch paint"));
        var edited = reloaded.Edit("Launch Paint", "Launch   paint", ["center"]);
        Assert.AreEqual("center", edited.Lookup("launch paint"));
        Assert.ThrowsExactly<ArgumentException>(() => edited.Edit("Launch Paint", "launch chrome", ["center"]));
        CollectionAssert.AreEqual(steps, reloaded.Steps("Start work"));
        var commands = reloaded.Steps("Start work").Select(LocalDesktopCommand.Parse).ToArray();
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.PlaceApp, 3, "Left") { Application = "code" }, commands[0]);
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.PlaceApp, 3, "Right") { Application = "code" }, commands[1]);
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.Launch, 5, "Maximize") { Application = "edge" }, commands[2]);
        Assert.ThrowsExactly<ArgumentException>(() => saved.With("launch chrome", "center"));
        Assert.IsNull(LocalDesktopCommand.ParseSuggestion("launch edge"));
    }

    [TestMethod]
    public void InvalidWorkflowTailRejectsTheEntirePlanBeforeTargetResolution() {
        foreach (var tail in new[] {
            "", "launch edge --new-window", "launch powershell", @"launch C:\Windows\notepad.exe",
            "launch edge | launch EDGE monitor 2", "place chrome.exe monitor 3", "place * monitor 1",
            "launch notepad\nidentify displays", "launch edge monitor 0 left", "place code right",
            "remember layout", "check taskbar", "restore displays | undo restore"
        }) {
            string plan = "detect displays | " + tail;
            Assert.IsNull(DesktopWorkflow.Parse(plan, true), plan);
            Assert.IsNull(DesktopWorkflow.Parse(plan, false), plan);
        }
        const string local = "detect displays | pause hotkeys";
        Assert.IsNotNull(DesktopWorkflow.Parse(local, false));
        Assert.IsNull(DesktopWorkflow.Parse(local, true));
        string limit = string.Join("|", Enumerable.Repeat("identify displays", 8));
        Assert.AreEqual(8, DesktopWorkflow.Parse(limit, true)?.Length);
        Assert.IsNull(DesktopWorkflow.Parse(limit + "|launch edge", true));
    }

    [TestMethod]
    public void SpokenPlacementsFollowCurrentDisplayNumbersAndKeepExistingNames() {
        var saved = CustomCommands.Parse("""{"Monitor six left":"identify displays"}""");
        var words = saved.VoicePhrases([2, 6, 8, 24]);
        CollectionAssert.DoesNotContain(words, "monitor one left");
        Assert.AreEqual(1, words.Count(w => w.Equals("monitor six left", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual("identify displays", saved.Lookup("monitor six left"));
        CollectionAssert.Contains(words, "monitor eight top right");
        CollectionAssert.Contains(words, "monitor 24 center");
        foreach (string text in words) {
            Assert.IsNotNull(LocalDesktopCommand.Parse(saved.Lookup(text) ?? text), text);
        }
    }

    [TestMethod]
    public void SavedPhrasesRoundTripThroughTheLocalVoiceVocabularyOnly() {
        var original = new CustomCommands();
        var saved = CustomCommands.Parse(original.With("  Wracam   do pracy  ", "restore displays")
            .With("Signing desk", "monitor 5 top right").Serialize());
        Assert.IsNull(original.Lookup("wracam do pracy"));
        Assert.AreEqual("restore displays", saved.Lookup("WRACAM DO PRACY"));
        Assert.IsNull(LocalDesktopCommand.ParseSuggestion("Signing desk"));
        var words = saved.VoicePhrases();
        CollectionAssert.Contains(words, "Wracam do pracy");
        foreach (string text in words) {
            Assert.IsNotNull(LocalDesktopCommand.Parse(saved.Lookup(text) ?? text), text);
        }
        var removed = saved.Without("signing desk");
        CollectionAssert.DoesNotContain(removed.VoicePhrases(), "Signing desk");
        Assert.AreEqual("monitor 5 top right", saved.Lookup("Signing desk"));
    }

    [TestMethod]
    public void SavedPhrasesRejectAmbiguousOrIndirectCommandsEvenWhenLoadedFromDisk() {
        var saved = new CustomCommands().With("Work time", "preview layout");
        Assert.ThrowsExactly<ArgumentException>(() => saved.With("work   TIME", "restore displays"));
        Assert.ThrowsExactly<ArgumentException>(() => saved.With("Center", "restore displays"));
        Assert.ThrowsExactly<ArgumentException>(() => saved.With("Go back", "work time"));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"My command":"center and pause hotkeys"}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"Test":"center","TEST":"restore displays"}"""));
        Assert.ThrowsExactly<System.Text.Json.JsonException>(() => CustomCommands.Parse("""{"Test":"center","Test":"restore displays"}"""));
    }

    [TestMethod]
    public void MixedWorkspaceRetainsOrderedLocalStepsWithoutExposingAnExecutableAlias() {
        var existing = CustomCommands.Parse("""{"One action":"center"}""");
        string[] steps = ["detect displays", "restore displays", "resume hotkeys"];
        var saved = existing.WithSteps("Start work", steps);
        var reloaded = CustomCommands.Parse(saved.Serialize());
        CollectionAssert.AreEqual(steps, reloaded.Steps("Start   WORK"));
        Assert.AreEqual("center", reloaded.Lookup("One action"));
        CollectionAssert.Contains(reloaded.VoicePhrases(), "Start work");
        Assert.IsNull(LocalDesktopCommand.ParseSuggestion("Start work"));
        var edited = reloaded.Steps("Start work");
        edited[1] = "undo restore";
        CollectionAssert.AreEqual(steps, reloaded.Steps("Start work"));
        Assert.AreEqual(0, existing.Steps("Start work").Length);
    }

    [TestMethod]
    public void InvalidSequenceCannotRunAPartialPlanOrChainSavedPhrases() {
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":"center","B":["detect displays","A"]}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":["center","remember layout"]}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":["restore displays","undo restore"]}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":["monitor 1 center","top left"]}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":["detect displays",null]}"""));
        Assert.ThrowsExactly<ArgumentException>(() => CustomCommands.Parse("""{"A":[]}"""));
        var many = Enumerable.Repeat("detect displays", 9).ToArray();
        Assert.ThrowsExactly<ArgumentException>(() => new CustomCommands().WithSteps("A", many));
    }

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
    public void AssistantOnlySuggestsOneSupportedActionAndCannotOverwriteTheSnapshot() {
        Assert.AreEqual(new LocalDesktopCommand(DesktopCommandKind.Place, 5, "Top Right"),
            LocalDesktopCommand.ParseSuggestion("monitor 5 top right"));
        Assert.AreEqual(DesktopCommandKind.CheckTaskbar, LocalDesktopCommand.ParseSuggestion("check taskbar")?.Kind);
        foreach (var privileged in new[] { "remember my layout", "pause hotkeys", "resume hotkeys" }) {
            Assert.IsNotNull(LocalDesktopCommand.Parse(privileged));
            Assert.IsNull(LocalDesktopCommand.ParseSuggestion(privileged));
        }
        foreach (var invalid in new[] { "center\nrestore displays", "unknown", "display 0", "center; run", "top left and maximize" }) {
            Assert.IsNull(LocalDesktopCommand.ParseSuggestion(invalid));
        }
    }

    [TestMethod]
    public void TaskbarObservationHonorsDuplicateButtonsAndMissingExplorerEvidence() {
        var placement = new TaskbarPlacement(5, 2, TaskbarPlacement.Preference(null, 2, true), [1, 2, 5]);
        Assert.AreEqual(true, placement.ExpectedOn(5));
        Assert.AreEqual(false, placement.ExpectedOn(2));
        Assert.IsNull(placement.ExpectedOn(4));
        Assert.IsNull((placement with { Bars = [1, 2] }).ExpectedOn(1));
        Assert.IsNull((placement with { Buttons = TaskbarPlacement.Preference(0, 2, true) }).ExpectedOn(2));
        var both = placement with { Buttons = TaskbarPlacement.Preference(1, 1, true) };
        Assert.AreEqual(true, both.ExpectedOn(2));
        Assert.AreEqual(true, both.ExpectedOn(5));
        Assert.AreEqual(false, both.ExpectedOn(1));
        Assert.AreEqual(true, (placement with { Buttons = TaskbarPlacement.Preference(1, 0, true) }).ExpectedOn(1));
        var primary = placement with { Bars = [2], Buttons = TaskbarPlacement.Preference(0, null, false) };
        Assert.AreEqual(true, primary.ExpectedOn(2));
    }

    [TestMethod]
    public void RoundTripRequiresMismatchAndRoomForAnUnscaledWindowOnBothDisplays() {
        var layout = new DisplayArrangement(Enumerable.Range(1, 5).Select(n => Area(n) with { Number = n }));
        var placement = new TaskbarPlacement(2, 2, TaskbarButtons.Window, [1, 2, 3, 4, 5]);
        var window = Window(3, 50);
        Assert.AreEqual((-1210, 335), placement.TemporaryPosition(layout, window, 1)!.Value);
        Assert.IsNull(placement.TemporaryPosition(layout, window, 2));
        Assert.IsNull(placement.TemporaryPosition(layout, window, 4));
        Assert.IsNull(placement.TemporaryPosition(layout, Window(3, -120), 1));
        window.Bottom = 1080;
        Assert.IsNull(placement.TemporaryPosition(layout, window, 1));
        window.Bottom = 400;
        window.State = WindowState.Maximize;
        Assert.IsNull(placement.TemporaryPosition(layout, window, 1));
    }

    [TestMethod]
    public void AssistantTimingExcludesFirstAndIncorrectRepliesWithoutHidingWrongTargetsOrUnexpectedAccepts() {
        var target = new LocalDesktopCommand(DesktopCommandKind.Place, 3, "Top Right");
        var other = target with { Display = 2 };
        var report = CommandMeasurements.Summarize([
            CommandMeasurement.Suggestion(target, target, 900),
            CommandMeasurement.Suggestion(target, other, 1),
            CommandMeasurement.Suggestion(null, target, 2),
            CommandMeasurement.Suggestion(target, null, 3),
            CommandMeasurement.Suggestion(null, null, 35),
            new CommandMeasurement(8, 24, true),
            new CommandMeasurement(5, 65, true)
        ]);
        Assert.AreEqual(7, report.Samples);
        Assert.AreEqual(4, report.Correct);
        Assert.AreEqual(1, report.WrongTargets);
        Assert.AreEqual(1, report.UnexpectedAccepts);
        Assert.AreEqual(3, report.WarmSamples);
        Assert.AreEqual(900d, report.First.Total);
        Assert.AreEqual(8d, report.MedianPlan);
        Assert.AreEqual(35d, report.MedianTotal);
        Assert.AreEqual(65d, report.P95Total);

        var missed = CommandMeasurements.Summarize([report.First, CommandMeasurement.Suggestion(target, null, 4)]);
        Assert.IsNull(missed.MedianTotal);
        Assert.IsNull(missed.P95Total);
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
