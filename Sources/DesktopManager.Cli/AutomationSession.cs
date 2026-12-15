using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace DesktopManager.Cli;

// Only the serial stdio reader touches this state. A worker owns one fully bound
// request array and publishes its terminal report through the task.
internal sealed class AutomationSession : IDisposable {
    private readonly OrderedDictionary<string, AppInventory> _observations = new();
    private readonly OrderedDictionary<string, DesktopControlActionResult> _receipts = new();
    private CancellationTokenSource? _cancel;
    private Task<WorkflowRun>? _work;
    private string? _runId;

    private static string Store<T>(OrderedDictionary<string, T> cache, T item, int limit) {
        if (cache.Count == limit) {
            cache.RemoveAt(0);
        }
        string id = Guid.NewGuid().ToString("N");
        cache.Add(id, item);
        return id;
    }

    internal object Observe(AppInventory snapshot) =>
        new { observationId = Store(_observations, snapshot, 8), snapshot };

    internal AppInventory Get(string id) => _observations.TryGetValue(id, out var item)
        ? item : throw new CommandLineException("Unknown observation. Observe the application again.");

    internal object Remember(DesktopControlActionResult result) =>
        new { receiptId = Store(_receipts, result, 32), result };

    internal DesktopControlActionResult Verify(string id) => _receipts.TryGetValue(id, out var item)
        ? item : throw new CommandLineException("Unknown action receipt.");

    internal object Begin(DesktopControlActionRequest[] requests, Func<string, bool> allow, uint processId) {
        if (_work is { IsCompleted: false }) {
            throw new CommandLineException("A workflow is already running.");
        }
        _cancel?.Dispose();
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        _runId = Guid.NewGuid().ToString("N");
        _work = Task.Run(() => ControlWorkflow.Execute(requests, allow, processId, token));
        return new { runId = _runId, status = "started" };
    }

    internal object Report() => new {
        observations = _observations.Count,
        receipts = _receipts.Select(p => new { receiptId = p.Key, p.Value.Outcome, p.Value.Verified, p.Value.Reason,
            p.Value.ValidationMilliseconds, p.Value.DispatchMilliseconds, p.Value.VerificationMilliseconds }).ToArray(),
        runId = _runId,
        status = _work == null ? "idle" : !_work.IsCompleted ? "running"
            : _work.IsCompletedSuccessfully ? _work.Result.Status : "outcome-unknown",
        steps = _work?.IsCompletedSuccessfully == true ? _work.Result.Steps : null
    };

    internal object Stop() {
        _cancel?.Cancel();
        _observations.Clear();
        _receipts.Clear();
        return Report();
    }

    public void Dispose() {
        Stop();
        _cancel?.Dispose();
    }
}
