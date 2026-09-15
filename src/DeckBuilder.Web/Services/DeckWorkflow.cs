using System.Diagnostics;
using DeckBuilder.Core.Arena;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Web.Services;

/// <summary>Import, matching and analysis on the UI thread, yielding often enough to keep the page responsive.</summary>
public sealed class DeckWorkflow
{
    private const string CollectionKey = "collection.text";
    private const string ProviderKey = "collection.provider";
    private const string FormatKey = "settings.format";
    private const string LanguageKey = "settings.language";
    private const int EagerBuildLimit = 12;

    private readonly AppState _state;
    private readonly IndexClient _index;
    private readonly IAppStorage _storage;
    private DeckEngine? _engine;
    private CancellationTokenSource? _analysis;

    public DeckWorkflow(AppState state, IndexClient index, IAppStorage storage)
    {
        _state = state;
        _index = index;
        _storage = storage;
    }

    private DeckEngine Engine => _engine ??= new DeckEngine(_state.Index ?? throw new InvalidOperationException("index not loaded"));

    public async Task RestoreAsync()
    {
        var language = await _storage.GetAsync(LanguageKey);
        if (language == "pl") _state.Language = Language.Pl;
        var format = await _storage.GetAsync(FormatKey);
        _state.Format = format is not null && Formats.TryParse(format, out var f) ? f : null;
        _state.Notify();

        var text = await _storage.GetAsync(CollectionKey);
        if (!string.IsNullOrWhiteSpace(text) && _state.IndexReady)
        {
            var provider = await _storage.GetAsync(ProviderKey);
            await ImportAsync(text, provider, persist: false);
        }
    }

    public async Task SaveSettingsAsync()
    {
        await _storage.SetAsync(LanguageKey, _state.Language == Language.Pl ? "pl" : "en");
        if (_state.Format is { } f) await _storage.SetAsync(FormatKey, Formats.Key(f));
        else await _storage.RemoveAsync(FormatKey);
    }

    public async Task ImportAsync(string text, string? providerId, bool persist = true)
    {
        if (!_state.IndexReady) return;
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
            await _index.PreloadShardsAsync(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!), CancellationToken.None);
            ArenaIdMap? arenaIds = null;
            if (parsed.Arena is not null || parsed.Rows.Any(r => r.ArenaId is not null))
                arenaIds = await _index.EnsureArenaIdsAsync(CancellationToken.None);
            var collection = new CollectionMatcher(_state.Index!, _index.Lookup, arenaIds).Match(parsed.Rows);
            _state.RawText = text;
            _state.Parsed = parsed;
            _state.Collection = collection;
            if (persist)
            {
                await _storage.SetAsync(CollectionKey, text);
                await _storage.SetAsync(ProviderKey, providerId ?? "auto");
            }
        }
        finally
        {
            _state.Importing = false;
            _state.Notify();
        }
        if (_state.HasCollection) _ = AnalyzeAsync();
    }

    /// <summary>Imports cards read from Arena logs; only the compact JSON form is kept on the device, never the log.</summary>
    public Task ImportArenaAsync(ArenaCollection arena) => ImportAsync(arena.ToJson(), ArenaCollection.ProviderId);

    public async Task ClearCollectionAsync()
    {
        _analysis?.Cancel();
        _state.RawText = null;
        _state.Parsed = null;
        _state.Collection = null;
        _state.ImportError = null;
        _state.ClearResults();
        await _storage.RemoveAsync(CollectionKey);
        await _storage.RemoveAsync(ProviderKey);
        _state.Notify();
    }

    /// <summary>Scores every unit, then builds decks for the best units that pass their gates.</summary>
    public async Task AnalyzeAsync()
    {
        if (!_state.HasCollection || !_state.IndexReady) return;
        _analysis?.Cancel();
        var cts = _analysis = new CancellationTokenSource();
        var ct = cts.Token;
        var collection = _state.Collection!;
        var format = _state.Format;
        _state.ClearResults();
        _state.Analyzing = true;
        _state.AnalysisStatus = "scoring";
        _state.Notify();

        try
        {
            var engine = Engine;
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
                _state.Notify();
                await Task.Delay(1, ct);
            }
            _state.AnalysisProgress = 1;
            _state.AnalysisStatus = "done";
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
        if (feasibility is null || !feasibility.PassesGate) return null;
        try
        {
            deck = Engine.Build(feasibility, _state.Format);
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
