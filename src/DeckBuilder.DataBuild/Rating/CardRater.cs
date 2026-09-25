using System.Text.Json;
using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Rating;

public sealed class RateOptions
{
    public required string ConfigDir { get; init; }
    public required string CacheDir { get; init; }
    /// <summary>Rate only the cards of this collection export; null rates every card on MTG Arena.</summary>
    public string? CollectionPath { get; init; }
    public int BatchSize { get; init; } = 40;
    public int Parallel { get; init; } = 3;
    /// <summary>Most cards rated in this run.</summary>
    public int Limit { get; init; } = int.MaxValue;
    /// <summary>Rate cards again even when the file already has them.</summary>
    public bool Force { get; init; }
    /// <summary>Recorded on every rating (the model alias given to the CLI).</summary>
    public string Model { get; init; } = "";
}

public sealed class RateReport
{
    public int Candidates { get; set; }
    public int AlreadyRated { get; set; }
    public int Queued { get; set; }
    public int Rated { get; set; }
    public int Missing { get; set; }
    public int FailedBatches { get; set; }
    public string? StoppedBecause { get; set; }
}

/// <summary>
/// Rates cards with Claude in batches and keeps config/card-ratings.jsonl up to date after every batch,
/// so an interrupted run (usage limit, Ctrl+C) resumes where it stopped.
/// </summary>
public sealed class CardRater
{
    /// <summary>Asks the model about one batch (the text of <see cref="RatingPrompt.Cards"/>) and returns its JSON answer.</summary>
    public delegate Task<JsonElement> AskAsync(string input, CancellationToken ct);

    private readonly RateOptions _options;
    private readonly TextWriter _log;

    public CardRater(RateOptions options, TextWriter log)
    {
        _options = options;
        _log = log;
    }

    public sealed record CardPool(List<ProcessedCard> Cards, HashSet<string> ArenaOracleIds, Dictionary<int, string> OracleByArenaId);

    /// <summary>Every playable card of the cached Scryfall bulk file, and which of them exist on MTG Arena.</summary>
    public static async Task<CardPool> LoadCardsAsync(string cacheDir, TextWriter log, CancellationToken ct)
    {
        using var http = new HttpClient();
        var bulk = await new ScryfallBulkClient(http, cacheDir, log).EnsureAsync("default_cards", null, force: false, offline: true, ct);
        var processor = new CardProcessor();
        await foreach (var card in JsonlReader.ReadAsync(bulk.Path, ScryfallJsonContext.Default.ScryfallCard, ct)) processor.Add(card);
        var cards = processor.Finish();

        var arena = new HashSet<string>(StringComparer.Ordinal);
        var byArenaId = new Dictionary<int, string>();
        var oracleByName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in cards) oracleByName.TryAdd(c.Name, c.OracleId);
        foreach (var p in processor.ArenaPrintings)
        {
            // Alchemy rebalances ("A-Name") stand for the paper card of the same name.
            var oracle = p.Name.StartsWith("A-", StringComparison.Ordinal) && oracleByName.TryGetValue(p.Name[2..].Replace(" // A-", " // ", StringComparison.Ordinal), out var baseOracle)
                ? baseOracle
                : p.OracleId;
            arena.Add(oracle);
            byArenaId.TryAdd(p.ArenaId, oracle);
        }
        return new CardPool(cards, arena, byArenaId);
    }

    /// <summary>Cards to rate: the collection's (by name, face name or Arena id) or every Arena card; never basic lands.</summary>
    public static List<ProcessedCard> SelectCandidates(CardPool pool, IReadOnlyList<CollectionRow>? collection)
    {
        static bool Playable(ProcessedCard c) => (c.Types & (CardType.Basic | CardType.Land)) != (CardType.Basic | CardType.Land);
        if (collection is null) return pool.Cards.Where(c => Playable(c) && pool.ArenaOracleIds.Contains(c.OracleId)).ToList();

        var byName = new Dictionary<string, ProcessedCard>(StringComparer.Ordinal);
        foreach (var c in pool.Cards)
        {
            byName.TryAdd(NameKey.Normalize(c.Name), c);
            foreach (var f in c.Faces) byName.TryAdd(NameKey.Normalize(f.Name), c);
        }
        var byOracle = pool.Cards.ToDictionary(c => c.OracleId, StringComparer.Ordinal);
        var wanted = new Dictionary<string, ProcessedCard>(StringComparer.Ordinal);
        foreach (var row in collection)
        {
            ProcessedCard? card = null;
            if (row.ArenaId is { } arenaId && pool.OracleByArenaId.TryGetValue(arenaId, out var oracle)) byOracle.TryGetValue(oracle, out card);
            if (card is null && row.Name.Length > 0) byName.TryGetValue(NameKey.Normalize(row.Name), out card);
            if (card is not null && Playable(card)) wanted.TryAdd(card.OracleId, card);
        }
        return wanted.Values.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
    }

    public async Task<RateReport> RunAsync(IReadOnlyList<ProcessedCard> candidates, IReadOnlyList<ArchetypeDefinition> archetypes, AskAsync ask, CancellationToken ct)
    {
        var path = RatingsFile.PathIn(_options.ConfigDir);
        var ratings = RatingsFile.Load(path);
        var report = new RateReport { Candidates = candidates.Count };
        var queue = new List<ProcessedCard>();
        foreach (var c in candidates)
        {
            if (!_options.Force && ratings.ContainsKey(c.OracleId)) report.AlreadyRated++;
            else if (queue.Count < _options.Limit) queue.Add(c);
        }
        report.Queued = queue.Count;
        var batches = queue.Chunk(Math.Max(1, _options.BatchSize)).ToList();
        _log.WriteLine($"{candidates.Count} cards, {report.AlreadyRated} already rated, rating {queue.Count} in {batches.Count} batches of up to {_options.BatchSize} ({_options.Parallel} at a time)");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var gate = new SemaphoreSlim(Math.Max(1, _options.Parallel));
        var saveLock = new object();
        var done = 0;

        async Task RunBatch(ProcessedCard[] batch, int number)
        {
            await gate.WaitAsync(stop.Token);
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        var answer = await ask(RatingPrompt.Cards(batch), stop.Token);
                        var (rated, missing) = ParseAnswer(answer, batch, archetypes, _options.Model);
                        lock (saveLock)
                        {
                            foreach (var r in rated) ratings[r.OracleId] = r;
                            RatingsFile.Save(path, ratings.Values);
                            report.Rated += rated.Count;
                            report.Missing += missing.Count;
                            done++;
                            _log.WriteLine($"  batch {number}/{batches.Count}: {rated.Count} rated" + (missing.Count > 0 ? $", missing {string.Join(", ", missing)}" : "") + $" ({done}/{batches.Count} done)");
                        }
                        return;
                    }
                    catch (ClaudeCliException e) when (!e.Fatal && attempt < 2)
                    {
                        _log.WriteLine($"  batch {number}: {e.Message}; retrying");
                    }
                }
            }
            catch (ClaudeCliException e)
            {
                lock (saveLock)
                {
                    report.FailedBatches++;
                    _log.WriteLine($"  batch {number} failed: {e.Message}");
                    if (e.Fatal && report.StoppedBecause is null)
                    {
                        report.StoppedBecause = e.Message;
                        stop.Cancel();
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested && !ct.IsCancellationRequested)
            {
            }
            finally
            {
                gate.Release();
            }
        }

        try
        {
            await Task.WhenAll(batches.Select((b, i) => RunBatch(b, i + 1)));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        return report;
    }

    /// <summary>Ratings for the cards of the batch the answer names (exactly, or by normalized or front-face name); scores clamped to 0-10.</summary>
    public static (List<CardRating> Rated, List<string> Missing) ParseAnswer(JsonElement answer, IReadOnlyList<ProcessedCard> batch, IReadOnlyList<ArchetypeDefinition> archetypes, string model)
    {
        var byName = new Dictionary<string, ProcessedCard>(StringComparer.Ordinal);
        foreach (var c in batch)
        {
            byName.TryAdd(c.Name, c);
            byName.TryAdd(NameKey.Normalize(c.Name), c);
            byName.TryAdd(NameKey.Normalize(NameKey.FrontFace(c.Name)), c);
        }

        var rated = new Dictionary<string, CardRating>(StringComparer.Ordinal);
        if (answer.TryGetProperty("cards", out var cards) && cards.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in cards.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                if (!byName.TryGetValue(name, out var card) && !byName.TryGetValue(NameKey.Normalize(name), out card)) continue;
                if (!TryScore(item, "rating", out var rating) || !item.TryGetProperty("fit", out var fitElement) || fitElement.ValueKind != JsonValueKind.Object) continue;
                var fit = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var a in archetypes)
                    if (TryScore(fitElement, a.Id, out var score)) fit[a.Id] = score;
                if (fit.Count != archetypes.Count) continue;
                rated[card.OracleId] = new CardRating { OracleId = card.OracleId, Name = card.Name, Rating = rating, Fit = fit, Model = model.Length > 0 ? model : null };
            }
        }
        var missing = batch.Where(c => !rated.ContainsKey(c.OracleId)).Select(c => c.Name).ToList();
        return (rated.Values.ToList(), missing);
    }

    private static bool TryScore(JsonElement obj, string property, out int score)
    {
        score = 0;
        if (!obj.TryGetProperty(property, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d)) return false;
        score = Math.Clamp((int)Math.Round(d, MidpointRounding.AwayFromZero), 0, 10);
        return true;
    }
}
