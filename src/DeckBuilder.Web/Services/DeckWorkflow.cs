using System.Diagnostics;
using System.Text.Json;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Web.Services;

/// <summary>
/// Import and analysis on the UI thread. The collection is parsed here, the API returns only the matching
/// cards, and the deck engine runs over those few hundred cards, yielding often enough to keep the page responsive.
/// </summary>
public sealed class DeckWorkflow
{
    private const string CollectionKey = "collection.text";
    private const string ProviderKey = "collection.provider";
    private const string FormatKey = "settings.format";
    private const string LanguageKey = "settings.language";
    private const string MetaKeyPrefix = "meta.";
    private const int EagerBuildLimit = 12;

    private readonly AppState _state;
    private readonly ApiClient _api;
    private readonly IAppStorage _storage;
    private DeckEngine? _engine;
    private IndexMeta? _meta;
    private CancellationTokenSource? _analysis;

    public DeckWorkflow(AppState state, ApiClient api, IAppStorage storage)
    {
        _state = state;
        _api = api;
        _storage = storage;
    }

    /// <summary>Startup: API status, rules, saved settings, and the previously imported collection.</summary>
    public async Task StartAsync()
    {
        var clock = Stopwatch.StartNew();
        _state.StartupError = null;
        _state.Notify();
        try
        {
            var status = await _api.GetStatusAsync();
            if (status is null)
            {
                _state.StartupError = "unreachable";
                _state.Notify();
                return;
            }
            _state.Status = status;
            _state.AuthProviders = status.Providers;
            _state.AuthAvailable = status.Providers.Count > 0;
            if (status.IndexReady) _meta = await LoadMetaAsync(status.IndexVersion);
            _state.Ready = status.IndexReady && _meta is not null;
            Console.WriteLine($"[app] status+meta in {clock.ElapsedMilliseconds} ms");
            if (!_state.Ready) _state.StartupError = status.IndexError ?? "index";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _state.StartupError = "unreachable";
        }
        _state.Notify();

        var language = await _storage.GetAsync(LanguageKey);
        if (language == "pl") _state.Language = Language.Pl;
        var format = await _storage.GetAsync(FormatKey);
        _state.Format = format is not null && Formats.TryParse(format, out var f) ? f : null;
        _state.Notify();

        if (!_state.Ready) return;
        var text = await _storage.GetAsync(CollectionKey);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var provider = await _storage.GetAsync(ProviderKey);
            await ImportAsync(text, provider, persist: false);
        }
    }

    private async Task<IndexMeta?> LoadMetaAsync(string version)
    {
        var key = MetaKeyPrefix + version;
        var cached = await _storage.GetAsync(key);
        if (cached is not null)
        {
            try
            {
                var meta = JsonSerializer.Deserialize(cached, IndexJsonContext.Default.IndexMeta);
                if (meta is not null && meta.Version == version) return meta;
            }
            catch (JsonException)
            {
            }
        }
        var fresh = await _api.GetMetaAsync();
        if (fresh is not null) await _storage.SetAsync(key, JsonSerializer.Serialize(fresh, IndexJsonContext.Default.IndexMeta));
        return fresh;
    }

    public async Task SaveSettingsAsync()
    {
        await _storage.SetAsync(LanguageKey, _state.Language == Language.Pl ? "pl" : "en");
        if (_state.Format is { } f) await _storage.SetAsync(FormatKey, Formats.Key(f));
        else await _storage.RemoveAsync(FormatKey);
    }

    /// <summary>
    /// Imports cards read from MTG Arena logs in the browser. Only the compact JSON form (Arena card ids and counts)
    /// is sent to the API and kept on the device, never the log.
    /// </summary>
    public Task ImportArenaAsync(DeckBuilder.Core.Arena.ArenaCollection arena)
        => ImportAsync(arena.ToJson(), DeckBuilder.Core.Arena.ArenaCollection.ProviderId);

    public async Task ImportAsync(string text, string? providerId, bool persist = true)
    {
        if (!_state.Ready || _meta is null) return;
        _analysis?.Cancel();
        _state.Importing = true;
        _state.ImportError = null;
        _state.ClearResults();
        _state.Notify();
        try
        {
            await Task.Delay(1);
            var parsed = ProviderDetector.Parse(text, providerId);
            if (parsed.Error is not null)
            {
                _state.ImportError = parsed.Error;
                _state.Parsed = parsed;
                _state.Collection = null;
                return;
            }

            var clock = Stopwatch.StartNew();
            var rows = parsed.Rows.Select(r => new ResolveRow(r.Line, r.Name, r.Quantity, r.SetCode, r.CollectorNumber, r.ScryfallId, (int)r.Finish, r.ArenaId)).ToList();
            var (response, error) = await _api.ResolveAsync(new ResolveRequest(rows));
            if (response is null)
            {
                _state.ImportError = "api";
                _state.ImportErrorDetail = error;
                _state.Parsed = parsed;
                _state.Collection = null;
                return;
            }
            Console.WriteLine($"[app] resolve in {clock.ElapsedMilliseconds} ms ({response.Cards.Count} cards)");
            clock.Restart();
            if (response.IndexVersion != _meta.Version) _meta = await LoadMetaAsync(response.IndexVersion) ?? _meta;

            var index = CardIndex.Build(response.Cards, _meta);
            index.SetPrintingIds(response.PrintingIds);
            var report = new MatchReport { TotalRows = parsed.Rows.Count };
            foreach (var u in response.Unmatched) report.Unmatched.Add(new DeckBuilder.Core.Matching.UnmatchedRow(u.Line, u.Name, u.Quantity, u.Suggestion, u.Distance));
            foreach (var e in response.Excluded) report.Excluded.Add(new DeckBuilder.Core.Matching.ExcludedRow(e.Line, e.Name, e.Quantity, e.Reason));
            foreach (var fz in response.Fuzzy)
                if (fz.CardId >= 0 && fz.CardId < index.Cards.Length) report.Fuzzy.Add(new FuzzyMatch(fz.Line, fz.RawName, index.Cards[fz.CardId], fz.Distance));
            var collection = Collection.FromMatches(index,
                response.Matched.Select(m => (m.CardId, new OwnedPrinting(m.Line, m.PrintingId, m.Set, m.Number, (Finish)m.Finish, m.Quantity, (MatchMethod)m.Method))),
                report);

            _engine = new DeckEngine(index);
            Console.WriteLine($"[app] index built in {clock.ElapsedMilliseconds} ms");
            _state.Index = index;
            _state.RawText = text;
            _state.Parsed = parsed;
            _state.Collection = collection;
            if (persist)
            {
                await _storage.SetAsync(CollectionKey, text);
                await _storage.SetAsync(ProviderKey, providerId ?? "auto");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidDataException)
        {
            _state.ImportError = "api";
            _state.ImportErrorDetail = ex.Message;
            _state.Collection = null;
        }
        finally
        {
            _state.Importing = false;
            _state.Notify();
        }
        if (_state.HasCollection) _ = AnalyzeAsync();
    }

    public async Task ClearCollectionAsync()
    {
        _analysis?.Cancel();
        _state.RawText = null;
        _state.Parsed = null;
        _state.Collection = null;
        _state.Index = null;
        _engine = null;
        _state.ImportError = null;
        _state.ImportErrorDetail = null;
        _state.ClearResults();
        await _storage.RemoveAsync(CollectionKey);
        await _storage.RemoveAsync(ProviderKey);
        _state.Notify();
    }

    /// <summary>Scores every unit, then builds decks for the best units that pass their gates.</summary>
    public async Task AnalyzeAsync()
    {
        if (!_state.HasCollection || _engine is null) return;
        _analysis?.Cancel();
        var cts = _analysis = new CancellationTokenSource();
        var ct = cts.Token;
        var engine = _engine;
        var collection = _state.Collection!;
        var format = _state.Format;
        _state.ClearResults();
        _state.Analyzing = true;
        _state.AnalysisStatus = "scoring";
        _state.Notify();

        try
        {
            var total = Stopwatch.StartNew();
            var units = engine.Units;
            var ranked = new List<FeasibilityResult>(units.Count);
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < units.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                ranked.Add(engine.Score(units[i], collection, format));
                _state.AnalysisProgress = 0.4 * (i + 1) / units.Count;
                if (watch.ElapsedMilliseconds > 40)
                {
                    _state.Notify();
                    await Task.Delay(1, ct);
                    watch.Restart();
                }
            }
            ranked.Sort(FeasibilityScorer.Compare);
            _state.Ranked = ranked;

            var toBuild = ranked.Where(r => r.PassesGate).Take(EagerBuildLimit).ToList();
            _state.AnalysisStatus = "building";
            for (var i = 0; i < toBuild.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var f = toBuild[i];
                _state.Decks[f.Unit.Id] = engine.Build(f, format);
                _state.AnalysisProgress = 0.4 + 0.6 * (i + 1) / toBuild.Count;
                if (watch.ElapsedMilliseconds > 40)
                {
                    _state.Notify();
                    await Task.Delay(1, ct);
                    watch.Restart();
                }
            }
            _state.AnalysisProgress = 1;
            _state.AnalysisStatus = "done";
            Console.WriteLine($"[app] analysis done in {total.ElapsedMilliseconds} ms: {ranked.Count} units, {toBuild.Count} decks");
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer import or settings change
        }
        catch (InvalidOperationException ex)
        {
            _state.AnalysisError = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_analysis, cts)) _state.Analyzing = false;
            _state.Notify();
        }
    }

    /// <summary>Returns a deck, building it on demand for units outside the eager set.</summary>
    public Deck? GetDeck(string unitId)
    {
        if (_state.Decks.TryGetValue(unitId, out var deck)) return deck;
        var feasibility = _state.Ranked?.FirstOrDefault(r => r.Unit.Id == unitId);
        if (feasibility is null || !feasibility.PassesGate || _engine is null) return null;
        try
        {
            deck = _engine.Build(feasibility, _state.Format);
        }
        catch (InvalidOperationException ex)
        {
            _state.AnalysisError = ex.Message;
            return null;
        }
        _state.Decks[unitId] = deck;
        return deck;
    }

    public async Task SetFormatAsync(Format? format)
    {
        _state.Format = format;
        await SaveSettingsAsync();
        _state.Notify();
        if (_state.HasCollection) await AnalyzeAsync();
    }

    public async Task SetLanguageAsync(Language language)
    {
        _state.Language = language;
        await SaveSettingsAsync();
        _state.Notify();
    }
}
