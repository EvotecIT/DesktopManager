using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DesktopManager.Cli;

internal partial class AutomationWindow {
    private void Listen(object sender, RoutedEventArgs args) => Work(() => Assist(null));
    private void Ask(object sender, RoutedEventArgs args) => Work(() => Assist(Prompt.Text));

    private async Task Assist(string? instruction) {
        if (instruction != null && string.IsNullOrWhiteSpace(instruction)) {
            throw new CommandLineException("Describe what you want to inspect.");
        }
        Status.Text = instruction == null ? "Listening for one command…" : "Waiting for IntelligenceX…";
        string command = await InspectorAssistant.Request(instruction, _active!.Token);
        _active.Token.ThrowIfCancellationRequested();
        switch (command) {
            case "preview":
                Pages.SelectedIndex = 0;
                await Perform(false);
                break;
            case "highlight":
                await Outline();
                break;
            case "show code":
                Pages.SelectedIndex = 1;
                Report("Showing a preview command.");
                break;
            case "show history":
                Pages.SelectedIndex = 4;
                Report("Showing local session history.");
                break;
        }
    }
}

internal static class InspectorAssistant {
    // The host receives a constant program. User input travels over stdin only.
    internal const string Speech = """
        $ErrorActionPreference = 'Stop'
        Add-Type -AssemblyName System.Speech
        $engine = New-Object -TypeName System.Speech.Recognition.SpeechRecognitionEngine
        try {
            $commands = [System.Speech.Recognition.Choices]::new([string[]]@('preview','highlight','show code','show history'))
            $builder = [System.Speech.Recognition.GrammarBuilder]::new($commands)
            $engine.LoadGrammar([System.Speech.Recognition.Grammar]::new($builder))
            $engine.SetInputToDefaultAudioDevice()
            $match = $engine.Recognize([TimeSpan]::FromSeconds(5))
            if ($null -ne $match -and $match.Confidence -ge 0.7) {
                [Console]::WriteLine($match.Text)
            }
        } finally {
            $engine.Dispose()
        }
        """;

    internal const string Agent = """
        $ErrorActionPreference = 'Stop'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        $instruction = [Console]::In.ReadToEnd()
        $rules = 'Classify the instruction for a desktop inspector. Reply with exactly one phrase: preview, highlight, show code, show history or unknown. Do not use tools, access files or take actions.'
        $turn = Invoke-IntelligenceXChat -Login ChatGpt -NewThread -Text $instruction -Instructions $rules -ApprovalPolicy 'never'
        [Console]::WriteLine(($turn.Outputs.Text -join ' ').Trim())
        """;

    internal static string Parse(string output) {
        string command = output.Trim().ToLowerInvariant();
        return command is "preview" or "highlight" or "show code" or "show history" ? command :
            throw new CommandLineException("No supported command recognized. Nothing changed.");
    }

    internal static async Task<string> Request(string? instruction, CancellationToken token) {
        bool voice = instruction == null;
        string host = voice ? Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe");
        string unavailable = voice ? "Windows Speech Recognition unavailable. Check the recognizer and microphone." :
            "IntelligenceX unavailable. Check PowerShell 7, Invoke-IntelligenceXChat and your ChatGPT login.";
        if (!File.Exists(host)) {
            throw new CommandLineException(unavailable);
        }
        var start = new ProcessStartInfo(host) {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, StandardInputEncoding = new UTF8Encoding(false),
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", voice ? Speech : Agent }
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(voice ? 10 : 60));
        using var child = Process.Start(start) ?? throw new CommandLineException(unavailable);
        try {
            var output = child.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
            if (instruction != null) {
                await child.StandardInput.WriteAsync(instruction.AsMemory(), limit.Token);
            }
            child.StandardInput.Close();
            await child.WaitForExitAsync(limit.Token);
            await errors;
            if (child.ExitCode != 0) {
                throw new CommandLineException(unavailable);
            }
            return Parse(await output);
        } finally {
            if (!child.HasExited) {
                child.Kill(entireProcessTree: true);
            }
        }
    }
}
