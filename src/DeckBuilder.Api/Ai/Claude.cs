using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckBuilder.DataBuild.Rating;

namespace DeckBuilder.Api.Ai;

/// <summary>The "Claude" settings: the Claude Code CLI the server runs, signed in on the host's subscription.</summary>
public sealed class ClaudeOptions
{
    public const string Section = "Claude";

    public bool Enabled { get; set; } = true;
    /// <summary>The claude executable: a name on PATH or a full path (e.g. the CLI bundled with the Claude desktop app).</summary>
    public string Command { get; set; } = "claude";
    public string Model { get; set; } = "opus";
    public string Effort { get; set; } = "medium";
    public int TimeoutSeconds { get; set; } = 300;
    /// <summary>CLI runs at the same time; more requests wait their turn.</summary>
    public int MaxConcurrent { get; set; } = 2;
    /// <summary>Guides and reviews one user may have written per 24 hours (cached answers are free).</summary>
    public int DailyLimit { get; set; } = 30;
}

/// <summary>One structured question to Claude: a system prompt, a JSON Schema for the answer, the input text.</summary>
public interface IClaude
{
    bool Available { get; }

    /// <summary>Model and effort, part of every cache key: another model writes another answer.</summary>
    string Model { get; }

    Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct);
}

/// <summary>Runs the Claude Code CLI in print mode (see <see cref="ClaudeCli"/>), a few at a time.</summary>
public sealed class ClaudeCliClient : IClaude
{
    private readonly ClaudeOptions _options;
    private readonly ILogger<ClaudeCliClient> _logger;
    private readonly SemaphoreSlim _slots;
    private readonly Lazy<string> _workDir = new(() => Directory.CreateTempSubdirectory("deckbuilder-claude-").FullName);
    private readonly string? _executable;

    public ClaudeCliClient(Microsoft.Extensions.Options.IOptions<ClaudeOptions> options, ILogger<ClaudeCliClient> logger)
    {
        _options = options.Value;
        _logger = logger;
        _slots = new SemaphoreSlim(Math.Max(1, _options.MaxConcurrent));
        _executable = _options.Enabled ? ClaudeCli.Find(_options.Command) : null;
        if (_options.Enabled && _executable is null)
            _logger.LogWarning("Claude CLI '{Command}' not found: the guide and the review of improvements are off", _options.Command);
    }

    public bool Available => _executable is not null;

    public string Model => _options.Model + "/" + _options.Effort;

    public async Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        if (_executable is null) throw new ClaudeCliException("Claude is not available on this server.", fatal: true);
        var cli = new ClaudeCli(new ClaudeCliOptions
        {
            Command = _executable,
            Model = _options.Model,
            Effort = _options.Effort,
            Timeout = TimeSpan.FromSeconds(Math.Max(30, _options.TimeoutSeconds)),
        });
        // One file per system prompt: an empty working folder keeps project instructions (CLAUDE.md) out of the conversation.
        var workDir = _workDir.Value;
        var systemFile = Path.Combine(workDir, "system-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(system)))[..16] + ".txt");
        if (!File.Exists(systemFile)) await File.WriteAllTextAsync(systemFile, system, new UTF8Encoding(false), ct);

        await _slots.WaitAsync(ct);
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var answer = await cli.RunAsync(systemFile, schema, input, workDir, ct);
            _logger.LogInformation("Claude answered in {Seconds:0.0} s ({Model})", watch.Elapsed.TotalSeconds, Model);
            return answer;
        }
        finally
        {
            _slots.Release();
        }
    }
}
