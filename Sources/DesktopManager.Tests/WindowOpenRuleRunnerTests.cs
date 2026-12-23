#if NET8_0_OR_GREATER
using System.Collections.Concurrent;
using DesktopManager.App.Core;

namespace DesktopManager.Tests;

[TestClass]
/// <summary>
/// Tests which windows count as newly opened and how often a rule places them.
/// </summary>
public class WindowOpenRuleRunnerTests {
    private static readonly IntPtr Handle = new(42);
    private readonly ConcurrentQueue<string> _placed = new();
    private volatile bool _suspended;
    private volatile bool _displaysChanging;

    [TestMethod]
    public async Task NewWindow_IsPlacedOnceEvenWhenShownAgain() {
        using var runner = Create(_ => Window("Inbox"));

        await runner.WindowShown(Handle);
        await runner.WindowShown(Handle);

        CollectionAssert.AreEqual(new[] { "mail" }, _placed.ToArray());
    }

    [TestMethod]
    public async Task ExistingWindow_IsLeftAloneUntilItsHandleIsReused() {
        using var runner = Create(_ => Window("Inbox"), Handle);

        await runner.WindowShown(Handle);
        Assert.IsTrue(_placed.IsEmpty);

        runner.WindowDestroyed(Handle);
        await runner.WindowShown(Handle);
        Assert.AreEqual(1, _placed.Count);
    }

    [TestMethod]
    public async Task LateTitle_IsMatchedWhenItArrives() {
        int reads = 0;
        using var runner = Create(_ => Interlocked.Increment(ref reads) switch { 1 => null, 2 => Window("Loading"), _ => Window("Inbox") });

        await runner.WindowShown(Handle);

        Assert.AreEqual(1, _placed.Count);
        Assert.AreEqual(3, reads);
    }

    [TestMethod]
    public async Task WindowOpenedDuringRestore_IsNotMovedAfterwards() {
        using var runner = Create(_ => Window("Inbox"));
        _suspended = true;
        await runner.WindowShown(Handle);

        _suspended = false;
        await runner.WindowShown(Handle);

        Assert.IsTrue(_placed.IsEmpty);
    }

    [TestMethod]
    public async Task WindowOpenedWhileDisplaysChange_IsPlacedOnceTheySettle() {
        using var runner = Create(_ => Window("Inbox"), settle: TimeSpan.FromMilliseconds(50));
        _displaysChanging = true;
        Task placing = runner.WindowShown(Handle);
        await Task.Delay(150);
        Assert.IsTrue(_placed.IsEmpty);

        _displaysChanging = false;
        await placing;

        Assert.AreEqual(1, _placed.Count);
    }

    [TestMethod]
    public async Task ManualRule_DoesNotRunForNewWindows() {
        using var runner = Create(_ => Window("Inbox"), runWhenOpened: false, settle: TimeSpan.FromMilliseconds(20));

        await runner.WindowShown(Handle);

        Assert.IsTrue(_placed.IsEmpty);
    }

    [TestMethod]
    public async Task ClosedWindow_StopsWaiting() {
        var seen = new TaskCompletionSource();
        using var runner = Create(_ => { seen.TrySetResult(); return null; }, settle: TimeSpan.FromMinutes(1));

        Task waiting = runner.WindowShown(Handle);
        await seen.Task;
        runner.WindowDestroyed(Handle);

        await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(_placed.IsEmpty);
    }

    private static WindowRuleObservation Window(string title) => new() { Handle = Handle, Title = title, ProcessName = "mail" };

    private WindowOpenRuleRunner Create(Func<IntPtr, WindowRuleObservation?> observe, IntPtr existing = default,
        bool runWhenOpened = true, TimeSpan? settle = null) {
        var layouts = new[] { new WindowLayoutProfileDefinition { Id = "default", Name = "Default", Rules = {
            new WindowRuleDefinition { Id = "mail", Name = "Mail", RunWhenOpened = runWhenOpened,
                Match = new WindowRuleMatchDefinition { TitlePattern = "Inbox" } }
        } } };
        return new WindowOpenRuleRunner(new[] { existing }, observe,
            window => WindowRuleEvaluator.Evaluate(layouts, window, openedOnly: true),
            (evaluation, _) => _placed.Enqueue(evaluation.Rule!.Id), () => _suspended, () => _displaysChanging,
            settle ?? TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(1));
    }
}
#endif
