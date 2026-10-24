using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Llm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DeckBuilder.Api.Ai;

/// <summary>Claude work in progress: its answer (JSON) when done, or why it failed.</summary>
public sealed class AiJob
{
    public required string Id { get; init; }
    public required string Key { get; init; }
    public required string Kind { get; init; }
    public required Guid? UserId { get; init; }
    public required Task<string> Answer { get; init; }
    public DateTime? FinishedAt { get; set; }

    public string Status => Answer.IsCompletedSuccessfully ? "done" : Answer.IsCompleted ? "failed" : "running";

    public string? Error => Answer.Exception?.InnerException switch
    {
        null => null,
        LanguageModelException e => e.Message,
        DesignException e => e.Message,
        OperationCanceledException => "The server stopped before Claude answered.",
        _ => "Claude's answer could not be used.",
    };
}

/// <summary>
/// Runs Claude questions as jobs that outlive the request asking for them (an answer takes up to a minute or two, and the player may
/// leave the page), one job per question, and keeps every answer in the database under the hash of what it was written from.
/// </summary>
public sealed class AiJobs
{
    private static readonly TimeSpan KeepFinished = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, AiJob> _byKey = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AiJob> _byId = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly IServiceScopeFactory _scopes;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<AiJobs> _logger;
    private readonly AiOptions _options;

    public AiJobs(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime, IOptions<AiOptions> options, ILogger<AiJobs> logger)
    {
        _scopes = scopes;
        _lifetime = lifetime;
        _logger = logger;
        _options = options.Value;
    }

    /// <summary>A stable key for everything an answer depends on.</summary>
    public static string Key(params string[] parts)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts)))).ToLowerInvariant();

    public async Task<AiAnswer?> CachedAsync(string key, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AiAnswers.AsNoTracking().FirstOrDefaultAsync(a => a.Key == key, ct);
    }

    /// <summary>
    /// Whether the user may have one more answer written today. Use without sign-in has no limit: anonymous on a server without
    /// sign-in, or the local account of the machine the server runs on.
    /// </summary>
    public async Task<bool> UnderLimitAsync(Guid? userId, CancellationToken ct)
    {
        if (userId is not { } id || id == LocalAccount.UserId || _options.DailyLimit <= 0) return true;
        var since = DateTime.UtcNow.AddDays(-1);
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var written = await db.AiAnswers.CountAsync(a => a.UserId == id && a.CreatedAt > since, ct);
        var running = _byKey.Values.Count(j => j.UserId == id && j.Status == "running");
        return written + running < _options.DailyLimit;
    }

    /// <summary>The job answering <paramref name="key"/>: the one already running, or a new one.</summary>
    public AiJob Start(string key, string kind, Guid? userId, Func<CancellationToken, Task<string>> run)
    {
        Sweep();
        lock (_gate)
        {
            if (_byKey.TryGetValue(key, out var running)) return running;
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var job = new AiJob { Id = Guid.NewGuid().ToString("N"), Key = key, Kind = kind, UserId = userId, Answer = answer.Task };
            _byKey[key] = job;
            _byId[job.Id] = job;
            _ = Task.Run(async () =>
            {
                try
                {
                    var json = await run(_lifetime.ApplicationStopping);
                    await StoreAsync(key, kind, userId, json);
                    answer.SetResult(json);
                }
                catch (Exception e)
                {
                    _logger.LogWarning(e, "Claude {Kind} job failed", kind);
                    answer.SetException(e);
                }
                finally
                {
                    job.FinishedAt = DateTime.UtcNow;
                    _byKey.TryRemove(new KeyValuePair<string, AiJob>(key, job));
                }
            });
            return job;
        }
    }

    /// <summary>The job answering <paramref name="key"/> right now, if any.</summary>
    public AiJob? Running(string key) => _byKey.GetValueOrDefault(key);

    public AiJob? Get(string id)
    {
        Sweep();
        return _byId.GetValueOrDefault(id);
    }

    private async Task StoreAsync(string key, string kind, Guid? userId, string json)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var existing = await db.AiAnswers.FirstOrDefaultAsync(a => a.Key == key);
        if (existing is null)
        {
            db.AiAnswers.Add(new AiAnswer { Key = key, Kind = kind, UserId = userId, Json = json, CreatedAt = DateTime.UtcNow });
        }
        else
        {
            existing.Json = json;
            existing.UserId = userId;
            existing.CreatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    private void Sweep()
    {
        var cutoff = DateTime.UtcNow - KeepFinished;
        foreach (var (id, job) in _byId)
            if (job.FinishedAt is { } done && done < cutoff) _byId.TryRemove(id, out _);
    }
}
