using System.Diagnostics;

namespace DesktopManager.App;

// All executable paths originate locally. Commands carry a catalog key, never a path or arguments.
internal sealed record WorkflowApplication(string Key, string Name, string? Executable) {
    internal static WorkflowApplication Resolve(string key) {
        if (key.StartsWith('@')) {
            var app = App.Catalog.Find(key);
            return new(key, app?.Process ?? key, app != null && WorkspaceApplication.Available(app.Executable) ? app.Executable : null);
        }
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static string? Find(params string[] paths) => paths.FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(p));
        string? SystemFile(string file) => Find(Path.Combine(Environment.SystemDirectory, file));
        string? Installed(string path) => Find(Path.Combine(programs, path), Path.Combine(x86, path));
        return key switch {
            "notepad" => new(key, "Notepad", SystemFile("notepad.exe")),
            "calculator" => new(key, "Calculator", SystemFile("calc.exe")),
            "paint" => new(key, "Paint", SystemFile("mspaint.exe")),
            "charmap" => new(key, "Character Map", SystemFile("charmap.exe")),
            "edge" => new(key, "Microsoft Edge", Installed(@"Microsoft\Edge\Application\msedge.exe")),
            "chrome" => new(key, "Google Chrome", Installed(@"Google\Chrome\Application\chrome.exe")),
            "firefox" => new(key, "Mozilla Firefox", Installed(@"Mozilla Firefox\firefox.exe")),
            "vscode" => new(key, "Visual Studio Code", Find(Path.Combine(programs, @"Microsoft VS Code\Code.exe"),
                Path.Combine(local, @"Programs\Microsoft VS Code\Code.exe"))),
            "visualstudio" => new(key, "Visual Studio", Find((from version in new[] { "18", "2022", "2019" }
                from edition in new[] { "Enterprise", "Professional", "Community", "Insiders", "Preview" }
                let root = version == "2019" ? x86 : programs
                select Path.Combine(root, "Microsoft Visual Studio", version, edition, @"Common7\IDE\devenv.exe")).ToArray())),
            _ => throw new ArgumentException("Choose an app from the list.")
        };
    }

    internal string LaunchIdentity => Executable == null ? Key :
        WorkspaceAppRecovery.CatalogKey(Path.GetFileNameWithoutExtension(Executable)) ?? Executable;

    internal void Verify() {
        if (Key.StartsWith('@') && WorkspaceCatalog.Load(WorkspaceRecoverySettings.GetDirectory(App.WorkspaceDirectory)).Find(Key)?.Executable != Executable) {
            throw new InvalidOperationException("The approved application changed. Check the app catalog.");
        }
        if (Executable == null || Resolve(Key).Executable != Executable) {
            throw new InvalidOperationException("The selected installation changed. Review the plan again.");
        }
    }

    internal static Task<WindowInfo?> SingleWindowAsync(int pid, Stopwatch elapsed, CancellationToken token) =>
        Task.Run(() => {
            var matches = new WindowManager().ObserveWindows(new WindowQueryOptions {
                ProcessId = pid, IncludeCloaked = false, IncludeEmptyTitles = false, IncludeOwned = false, IsVisible = true
            }, elapsed, 10000, token);
            return matches.Count == 1 && matches[0].ProcessId == pid ? matches[0] : null;
        }, token).WaitAsync(TimeSpan.FromMilliseconds(Math.Max(0, 10000 - elapsed.ElapsedMilliseconds)), token);

    internal static async Task<WindowInfo?> WaitForWindow(Process child, CancellationToken token) {
        int pid = child.Id;
        var timer = Stopwatch.StartNew();
        nint previous = 0;
        TimeSpan firstSeen = default;
        while (timer.ElapsedMilliseconds < 10000) {
            await Task.Delay((int)Math.Clamp(10000 - timer.ElapsedMilliseconds, 1, 150), token);
            if (child.HasExited) { break; }
            WindowInfo? window;
            try {
                window = await SingleWindowAsync(pid, timer, token);
            } catch (TimeoutException) {
                break;
            }
            token.ThrowIfCancellationRequested();
            if (timer.ElapsedMilliseconds >= 10000) { break; }
            if (window == null) { previous = 0; continue; }
            if (previous != window.Handle) {
                previous = window.Handle;
                firstSeen = timer.Elapsed;
                continue;
            }
            // Give short-lived splash windows time to yield to the main window.
            if (timer.Elapsed - firstSeen < TimeSpan.FromMilliseconds(600)) { continue; }
            if (child.HasExited) { break; }
            DisplayRecoverySession.RequireUnlocked();
            return window;
        }
        return null;
    }

    internal Process Start() {
        Verify();
        DisplayRecoverySession.RequireUnlocked();
        return Process.Start(new ProcessStartInfo(Executable!) {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Executable)!
        }) ?? throw new InvalidOperationException("Windows could not start the app.");
    }
}

internal sealed record WorkflowWindow(WindowInfo Window, WindowPosition Identity) {
    internal static async Task<IReadOnlyList<WorkflowWindow>> ReadAsync(CancellationToken token = default) {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        var elapsed = Stopwatch.StartNew();
        var budget = limit.Token;
        return await Task.Run(() => Read(elapsed, budget), budget).WaitAsync(budget);
    }

    private static IReadOnlyList<WorkflowWindow> Read(Stopwatch elapsed, CancellationToken token) {
        var manager = new WindowManager();
        var result = new List<WorkflowWindow>();
        foreach (var window in manager.ObserveWindows(new WindowQueryOptions {
            IncludeCloaked = false, IncludeOwned = false, IncludeEmptyTitles = false, IsVisible = true
        }, elapsed, 10000, token)) {
            token.ThrowIfCancellationRequested();
            if (window.ProcessId == Environment.ProcessId) { continue; }
            try {
                var identity = manager.GetWindowPosition(window);
                if (identity.ProcessId == window.ProcessId && DisplayRecoverySession.EligibleTarget(window) &&
                    !string.IsNullOrWhiteSpace(identity.ProcessName)) {
                    result.Add(new(window, identity));
                }
            } catch (InvalidOperationException) {
                // A window can disappear while the choice list is being populated.
            }
        }
        return result;
    }

    internal void VerifyPlacement(WindowInfo current) {
        if (current.Handle != Window.Handle || current.ThreadId != Window.ThreadId || current.ProcessId != Window.ProcessId ||
            current.Title != Window.Title || !current.IsVisible || current.IsOwned || current.IsCloaked) {
            throw new InvalidOperationException("The selected window changed during placement.");
        }
        Verify();
    }

    internal void Verify() => new WorkspaceWindowApi().VerifyIdentity(Identity);
}
