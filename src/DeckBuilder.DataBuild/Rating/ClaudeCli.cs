using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DeckBuilder.DataBuild.Rating;

/// <summary>A failed Claude CLI call. <see cref="Fatal"/> failures (not signed in, usage limit) stop the whole run.</summary>
public sealed class ClaudeCliException(string message, bool fatal) : Exception(message)
{
    public bool Fatal { get; } = fatal;
}

public sealed class ClaudeCliOptions
{
    /// <summary>The claude executable; on Windows an npm install's claude.cmd is resolved to the claude.exe it starts.</summary>
    public string Command { get; init; } = "claude";
    public string Model { get; init; } = "opus";
    public string Effort { get; init; } = "medium";
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// Runs one prompt through the Claude Code CLI in print mode (<c>claude -p</c>), on the signed-in subscription:
/// no tools, no MCP servers, no session saved, a replaced system prompt and a JSON Schema for the answer.
/// </summary>
public sealed class ClaudeCli
{
    private readonly ClaudeCliOptions _options;
    private readonly string _executable;

    public ClaudeCli(ClaudeCliOptions options)
    {
        _options = options;
        _executable = Resolve(options.Command);
    }

    /// <summary>Sends <paramref name="input"/> on stdin and returns the structured answer.</summary>
    public async Task<JsonElement> RunAsync(string systemPromptFile, string schema, string input, string workDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(_executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workDir,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[]
                 {
                     "-p", "--model", _options.Model, "--effort", _options.Effort, "--tools", "", "--strict-mcp-config",
                     "--no-session-persistence", "--disable-slash-commands", "--system-prompt-file", systemPromptFile,
                     "--output-format", "json", "--json-schema", schema,
                 })
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ClaudeCliException($"could not start '{_executable}': {e.Message}. Install Claude Code or pass --claude <path>.", fatal: true);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new ClaudeCliException($"no answer within {_options.Timeout.TotalMinutes:0} minutes", fatal: false);
        }
        return Parse(await stdout, await stderr);
    }

    /// <summary>Reads the print-mode JSON result: the structured answer, or the error it reports.</summary>
    public static JsonElement Parse(string stdout, string stderr)
    {
        JsonElement result;
        try
        {
            result = JsonDocument.Parse(stdout).RootElement.Clone();
        }
        catch (JsonException)
        {
            var detail = (stderr.Length > 0 ? stderr : stdout).Trim();
            throw new ClaudeCliException("unexpected CLI output: " + (detail.Length > 300 ? detail[..300] : detail), fatal: false);
        }

        var text = result.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
        if (result.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True)
            throw new ClaudeCliException(text.Length > 0 ? text : "the CLI reported an error", IsFatal(text));
        if (result.TryGetProperty("structured_output", out var structured) && structured.ValueKind == JsonValueKind.Object)
            return structured;

        // Older CLIs put the JSON answer in the result text, sometimes inside a code fence.
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            try
            {
                return JsonDocument.Parse(text[start..(end + 1)]).RootElement.Clone();
            }
            catch (JsonException)
            {
            }
        }
        throw new ClaudeCliException("the answer is not JSON: " + (text.Length > 300 ? text[..300] : text), fatal: false);
    }

    private static bool IsFatal(string message)
    {
        string[] fatal = ["authenticate", "log in", "login", "/login", "usage limit", "limit reached", "credit balance", "invalid api key"];
        return fatal.Any(f => message.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The executable <paramref name="command"/> starts (see <see cref="Resolve"/>), or null when there is none.</summary>
    public static string? Find(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var resolved = Resolve(command);
        if (Path.IsPathRooted(resolved) || resolved.Contains('/') || resolved.Contains('\\')) return File.Exists(resolved) ? Path.GetFullPath(resolved) : null;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var path = Path.Combine(dir, resolved);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>
    /// Process.Start runs executables only; an npm install puts claude.cmd on PATH, which starts
    /// node_modules/@anthropic-ai/claude-code/bin/claude.exe next to it.
    /// </summary>
    public static string Resolve(string command)
    {
        if (!OperatingSystem.IsWindows() || Path.IsPathRooted(command) || command.Contains('/') || command.Contains('\\')) return command;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var exe = Path.Combine(dir, command + ".exe");
            if (File.Exists(exe)) return exe;
            if (!File.Exists(Path.Combine(dir, command + ".cmd"))) continue;
            var npm = Path.Combine(dir, "node_modules", "@anthropic-ai", "claude-code", "bin", command + ".exe");
            if (File.Exists(npm)) return npm;
        }
        return command;
    }
}
