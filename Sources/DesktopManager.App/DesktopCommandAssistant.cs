using DesktopManager.App.Core;
using System.Diagnostics;
using System.Text;

namespace DesktopManager.App;

// One optional PowerShell host per open dialog. Each request starts a fresh IntelligenceX thread.
// The host receives only the typed instruction and the fixed grammar. No window inventory or titles.
internal sealed class DesktopCommandAssistant : IDisposable {
    private const string ProgramText = """
        $ErrorActionPreference = 'Stop'
        $WarningPreference = 'SilentlyContinue'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
        [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
        $rules = 'Translate a single desktop request into one English command. Reply with exactly one of: check taskbar, detect displays, identify displays, preview layout, restore displays, undo restore, or a placement for the current window. A placement is optionally "monitor N " (use the explicit positive display number only) then one of: top left, top, top right, left, center, right, bottom left, bottom, bottom right, maximize. For a numbered display with no position use center. For named apps, ambiguous, multiple or unsupported actions return unknown. Never use tools, access files, or take actions.'
        $workflow = 'Translate the request into 1 to 8 supported English actions on ONE line separated by |. Output actions only, no Markdown. Valid actions: detect displays, identify displays, preview layout, restore displays, undo restore, check taskbar (alone), a placement for the current window, place PROCESS monitor N POSITION, launch KEY, launch KEY monitor N POSITION. PROCESS means an existing app process name without .exe. KEY must be exactly notepad, calculator, paint, charmap, edge, chrome, firefox, vscode or visualstudio. For existing Edge, VS Code or Visual Studio use msedge, code or devenv. Only use launch for explicit launch requests. Combine opening and placing the same app into one launch action. Character Map supports launch only, no placement. Do not invent app names, display numbers or extra actions. N is an explicit positive display number. POSITION is top left, top, top right, left, center, right, bottom left, bottom, bottom right or maximize. Use center if unspecified. For the current window use POSITION or monitor N POSITION. For example: place code monitor 1 left | launch edge monitor 2 maximize. If ambiguous, unsupported, or any part cannot be expressed, reply unknown. Never use tools, access files, or take actions.'
        while ($null -ne ($line = [Console]::ReadLine())) {
            $id, $encoded = $line.Split(' ', 2)
            $planning = $id.StartsWith('P')
            $instructions = if ($planning) { $workflow } else { $rules }
            $maximum = if ($planning) { 1024 } else { 160 }
            $instruction = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
            try {
                $turn = Invoke-IntelligenceXChat -Login ChatGpt -NewThread -Text $instruction -Instructions $instructions -ApprovalPolicy 'never'
            } catch {
                if ($_.Exception.Message -match 'refresh[ _]token|invalid_grant|sign in again') {
                    [Console]::Write("$id !login`n")
                }
                exit 1
            }
            $reply = ($turn.Outputs.Text -join ' ').Trim()
            if (@($turn).Count -ne 1 -or @($turn.Outputs.Text).Count -ne 1 -or $reply.Length -gt $maximum -or $reply -match '\p{Cc}' -or $reply.StartsWith('!')) { $reply = '!invalid' }
            [Console]::Write("$id $reply`n")
        }
        """;

    private Process? _host;
    private bool _disposed;

    private static Process Start() {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7\pwsh.exe");
        var start = new ProcessStartInfo(path) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ArgumentList = { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", ProgramText }
        };
        var host = Process.Start(start) ?? throw new InvalidOperationException();
        _ = DrainErrors(host.StandardError.BaseStream);
        return host;
    }

    private static async Task DrainErrors(Stream stream) {
        try {
            await stream.CopyToAsync(Stream.Null).ConfigureAwait(false);
        } catch (Exception ex) when (ex is IOException or ObjectDisposedException) {
            // The owned host closed during cancellation.
        }
    }

    private static string? ReadResponse(StreamReader input, int maximum) {
        var line = new StringBuilder();
        try {
            while (line.Length <= maximum) {
                int next = input.Read();
                if (next == '\n') { return line.ToString(); }
                if (next < 0) { break; }
                line.Append((char)next);
            }
        } catch (Exception ex) when (ex is IOException or ObjectDisposedException) {
            // EOF and cancellation both invalidate the host.
        }
        return null;
    }

    internal async Task<LocalDesktopCommand?> Suggest(string text, CancellationToken token) {
        string? reply = await Request(text, false, token);
        return reply == null ? null : LocalDesktopCommand.ParseSuggestion(reply) ?? throw new InvalidDataException();
    }

    internal async Task<string[]?> Plan(string text, CancellationToken token) {
        string? reply = await Request(text, true, token);
        return reply == null ? null : DesktopWorkflow.Parse(reply, true) ?? throw new InvalidDataException();
    }

    private async Task<string?> Request(string text, bool planning, CancellationToken token) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (string.IsNullOrWhiteSpace(text) || text.Length > 256 || text.Any(char.IsControl)) { return null; }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        try {
            limit.Token.ThrowIfCancellationRequested();
            var host = _host ??= Start();
            string prefix = (planning ? "P" : "") + Guid.NewGuid().ToString("N") + " ";
            string request = prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            await host.StandardInput.WriteLineAsync(request.AsMemory(), limit.Token);
            // A Windows anonymous pipe read can block even after its token is cancelled.
            // Bound the wait independently and close the writer by stopping this host.
            var output = host.StandardOutput;
            var line = await Task.Run(() => ReadResponse(output, prefix.Length + (planning ? 1024 : 160))).WaitAsync(limit.Token);
            limit.Token.ThrowIfCancellationRequested();
            if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal)) {
                throw new InvalidOperationException();
            }
            string reply = line[prefix.Length..];
            if (reply == "!login") { throw new AssistantLoginException(); }
            if (reply.Equals("unknown", StringComparison.OrdinalIgnoreCase)) { return null; }
            return reply;
        } catch {
            Stop();
            throw;
        }
    }

    private void Stop() {
        var process = _host;
        _host = null;
        if (process == null) { return; }
        using (process) {
            try {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); }
            } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
                // Closing stdin also ends the read loop if the host is already shutting down.
                try { process.StandardInput.Close(); } catch (IOException) { }
            }
        }
    }

    public void Dispose() {
        _disposed = true;
        Stop();
    }
}

internal sealed class AssistantLoginException : Exception { }
