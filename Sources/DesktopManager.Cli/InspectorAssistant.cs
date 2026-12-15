using System.Diagnostics;
using System.IO;
using System.Text;

namespace DesktopManager.Cli;

internal static class InspectorAssistant {
    // The host receives a constant program. User input travels over stdin only.
    internal const string Speech = """
        $ErrorActionPreference = 'Stop'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $phrases = [Console]::In.ReadToEnd().Split([char]10)
        Add-Type -AssemblyName System.Speech
        $engine = New-Object -TypeName System.Speech.Recognition.SpeechRecognitionEngine
        try {
            $commands = [System.Speech.Recognition.Choices]::new([string[]]$phrases)
            $builder = [System.Speech.Recognition.GrammarBuilder]::new($commands)
            $builder.Culture = $engine.RecognizerInfo.Culture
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
        return instruction == null
            ? await Listen(["preview", "highlight", "show code", "show history"], token)
            : Parse(await Run(instruction, false, token));
    }

    internal static async Task<string> Listen(string[] phrases, CancellationToken token) {
        string reply = await Run(string.Join("\n", phrases), true, token);
        return Array.Find(phrases, phrase => phrase.Equals(reply.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new CommandLineException("No clear match. Try a saved phrase or a listed command.");
    }

    private static async Task<string> Run(string input, bool voice, CancellationToken token) {
        token.ThrowIfCancellationRequested();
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
        if (voice) { start.StandardOutputEncoding = Encoding.UTF8; }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(voice ? 10 : 60));
        using var child = Process.Start(start) ?? throw new CommandLineException(unavailable);
        void StopHost() {
            try {
                if (!child.HasExited) { child.Kill(entireProcessTree: true); }
            } catch (Exception) when (limit.IsCancellationRequested) {
                // A descendant can exit or refuse termination. Keep cancellation callbacks nonthrowing.
                try { if (!child.HasExited) { child.Kill(); } } catch (Exception) { }
            }
        }
        using var cancel = limit.Token.Register(StopHost);
        try {
            var output = child.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = child.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
            await child.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
            child.StandardInput.Close();
            await child.WaitForExitAsync(limit.Token);
            await errors;
            limit.Token.ThrowIfCancellationRequested();
            if (child.ExitCode != 0) {
                throw new CommandLineException(unavailable);
            }
            return await output;
        } catch (Exception) when (limit.IsCancellationRequested) {
            throw new OperationCanceledException(limit.Token);
        } finally {
            StopHost();
        }
    }
}
