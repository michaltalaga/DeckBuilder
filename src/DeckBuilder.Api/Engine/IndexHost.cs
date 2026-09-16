using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Api.Engine;

/// <summary>Loads the card index once at startup and keeps it in memory for matching, card search and the deck engine.</summary>
public sealed class IndexHost : IHostedService
{
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<IndexHost> _logger;

    public IndexHost(IConfiguration configuration, IHostEnvironment environment, ILogger<IndexHost> logger)
    {
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    public CardIndex? Index { get; private set; }
    public IndexDocument? Document { get; private set; }
    public IndexManifest? Manifest { get; private set; }
    public FilePrintingLookup? Lookup { get; private set; }
    /// <summary>MTG Arena card ids → cards; empty for indexes built before arena-ids.bin existed.</summary>
    public ArenaIdMap ArenaIds { get; private set; } = ArenaIdMap.Empty;
    public string? DataDir { get; private set; }
    public string? Error { get; private set; }

    private string[] _searchKeys = [];
    private Card[] _searchCards = [];

    public bool IsReady => Index is not null && Document is not null && Lookup is not null && Manifest is not null;

    /// <summary>
    /// Cards by name for a search box, letters and digits only and case-insensitive: the exact name first, then names that
    /// start with the query or have a word starting with it ("bolt" finds Lightning Bolt), then names containing it;
    /// the most played cards (EDHREC rank) first within each group.
    /// </summary>
    public IReadOnlyList<Card> SearchCards(string query, int limit)
    {
        var key = NameKey.Normalize(query);
        if (key.Length == 0 || limit <= 0) return [];
        var wordStart = " " + key;
        var exact = new List<Card>();
        var starts = new List<Card>();
        var inside = new List<Card>();
        // One pass over some 30k short keys: about a millisecond.
        for (var i = 0; i < _searchKeys.Length; i++)
        {
            var candidate = _searchKeys[i];
            if (candidate == key) exact.Add(_searchCards[i]);
            else if (candidate.StartsWith(key, StringComparison.Ordinal) || candidate.Contains(wordStart, StringComparison.Ordinal)) starts.Add(_searchCards[i]);
            else if (candidate.Contains(key, StringComparison.Ordinal)) inside.Add(_searchCards[i]);
        }
        return exact.Concat(ByPopularity(starts)).Concat(ByPopularity(inside)).Take(limit).ToList();

        static IEnumerable<Card> ByPopularity(List<Card> cards) => cards.OrderBy(c => c.PopularityKey).ThenBy(c => c.Name, StringComparer.Ordinal);
    }

    /// <summary>The card with exactly this canonical name, or null (unknown name, or no index loaded).</summary>
    public Card? FindCard(string name)
    {
        if (Index is null) return null;
        foreach (var card in Index.FindByName(NameKey.Normalize(name)))
            if (string.Equals(card.Name, name, StringComparison.Ordinal)) return card;
        return null;
    }

    private void BuildSearch(CardIndex index)
    {
        var entries = index.Cards
            .DistinctBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => (Key: NameKey.Normalize(c.Name), Card: c))
            .ToArray();
        _searchKeys = entries.Select(e => e.Key).ToArray();
        _searchCards = entries.Select(e => e.Card).ToArray();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var candidate in Candidates())
        {
            if (!File.Exists(Path.Combine(candidate, "manifest.json"))) continue;
            try
            {
                var (manifest, document, meta) = await IndexFiles.ReadAsync(candidate, cancellationToken);
                var index = CardIndex.Build(document, meta);
                var idsPath = Path.Combine(candidate, manifest.PrintingIds.Path);
                if (File.Exists(idsPath)) index.SetPrintingIds(await File.ReadAllBytesAsync(idsPath, cancellationToken));
                var arenaIds = await IndexFiles.LoadArenaIdsAsync(candidate, manifest, cancellationToken);
                BuildSearch(index);
                Manifest = manifest;
                Document = document;
                Index = index;
                Lookup = new FilePrintingLookup(candidate, manifest);
                ArenaIds = arenaIds;
                DataDir = candidate;
                Error = null;
                _logger.LogInformation("Card index {Version} loaded from {Path}: {Count} cards, {ArenaCount} Arena ids", manifest.Version, candidate, index.Cards.Length, arenaIds.Count);
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                Error = $"Card index at {candidate} could not be read: {ex.Message}";
                _logger.LogError(ex, "Card index at {Path} could not be read", candidate);
            }
        }
        Error ??= "No card index found. Run: dotnet run --project src/DeckBuilder.Cli -- data build --out src/DeckBuilder.Api/App_Data/index";
        _logger.LogWarning("{Error}", Error);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private IEnumerable<string> Candidates()
    {
        var configured = _configuration["Index:Path"];
        if (!string.IsNullOrWhiteSpace(configured)) yield return Path.GetFullPath(configured, _environment.ContentRootPath);
        yield return Path.Combine(_environment.ContentRootPath, "App_Data", "index");
        yield return Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "..", "artifacts", "data"));
        yield return Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "DeckBuilder.Web", "wwwroot", "data"));
    }
}
