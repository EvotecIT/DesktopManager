using System.Diagnostics;

namespace DesktopManager.App;

// All executable paths originate locally. Commands carry a catalog key, never a path or arguments.
internal sealed record WorkflowApplication(string Key, string Name, string? Executable) {
    internal static WorkflowApplication Resolve(string key) {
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

    internal void Verify() {
        if (Executable == null || Resolve(Key).Executable != Executable) {
            throw new InvalidOperationException("The selected installation changed. Review the plan again.");
        }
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
    internal static IReadOnlyList<WorkflowWindow> Read() {
        var manager = new WindowManager();
        var result = new List<WorkflowWindow>();
        foreach (var window in manager.GetWindows(new WindowQueryOptions {
            IncludeCloaked = false, IncludeOwned = false, IncludeEmptyTitles = false, IsVisible = true
        })) {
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

    internal void Verify() => new WorkspaceWindowApi().VerifyIdentity(Identity);
}
