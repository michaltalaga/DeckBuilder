using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DeckBuilder.Core.Llm;

/// <summary>
/// Claude through the Claude Code CLI in print mode (<c>claude -p</c>), on the subscription it is signed in with: no tools, no MCP
/// servers, no session saved, a replaced system prompt and a JSON Schema for the answer. It runs in an empty folder of its own, so no
/// project instructions (CLAUDE.md) reach the conversation.
/// </summary>
public sealed class ClaudeCodeModel : ILanguageModel
{
    public const string Provider = "claude-code";
    public const string DefaultModel = "opus";

    private readonly string _command;
    private readonly string? _executable;
    private readonly string _model;
    private readonly string _effort;
    private readonly TimeSpan _timeout;
    private readonly Lazy<string> _workDir = new(() => Directory.CreateTempSubdirectory("deckbuilder-claude-").FullName);

    public ClaudeCodeModel(LanguageModelOptions options)
    {
        _command = options.Command;
        _executable = Find(options.Command);
        _model = options.Model is { Length: > 0 } model ? model : DefaultModel;
        _effort = options.Effort;
        _timeout = options.Timeout;
    }

    public string Name => $"{Provider}/{_model}/{_effort}";

    public string? Unavailable => _executable is null ? $"the Claude Code CLI '{_command}' was not found: install Claude Code, or give the full path of claude" : null;

    /// <summary>Sends <paramref name="input"/> on stdin and returns the structured answer.</summary>
    public async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        if (_executable is null) throw new LanguageModelException(Unavailable!, fatal: true);
        // A system prompt file per question, so questions asked at the same time never share one.
        var systemFile = Path.Combine(_workDir.Value, "system-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(systemFile, system, new UTF8Encoding(false), ct);
        try
        {
            return await RunAsync(_executable, systemFile, schema, input, ct);
        }
        finally
        {
            try { File.Delete(systemFile); } catch (IOException) { }
        }
    }

    private async Task<JsonElement> RunAsync(string executable, string systemFile, string schema, string input, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _workDir.Value,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[]
                 {
                     "-p", "--model", _model, "--effort", _effort, "--tools", "", "--strict-mcp-config",
                     "--no-session-persistence", "--disable-slash-commands", "--system-prompt-file", systemFile,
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
            throw new LanguageModelException($"could not start '{executable}': {e.Message}", fatal: true);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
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
            throw new LanguageModelException($"no answer within {_timeout.TotalMinutes:0} minutes", fatal: false);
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
            throw new LanguageModelException("unexpected CLI output: " + (detail.Length > 300 ? detail[..300] : detail), fatal: false);
        }

        var text = result.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
        if (result.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True)
            throw new LanguageModelException(text.Length > 0 ? text : "the CLI reported an error", IsFatal(text));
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
        throw new LanguageModelException("the answer is not JSON: " + (text.Length > 300 ? text[..300] : text), fatal: false);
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
