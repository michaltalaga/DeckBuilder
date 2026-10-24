using System.Text;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Api.Engine;

/// <summary>A page of search hits and how many cards matched the query in all.</summary>
public sealed record CardSearchPage(IReadOnlyList<Card> Cards, int Total)
{
    public static readonly CardSearchPage Empty = new([], 0);
}

/// <summary>
/// Loads the card index once at startup and keeps it in memory for matching, card search and the deck engine. Without one it builds it
/// from Scryfall's card data first, in the background, while the web app shows how far it is.
/// </summary>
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
    /// <summary>Set codes of the index's printings, which tell real sets from token sets when matching.</summary>
    public IReadOnlySet<string> Sets { get; private set; } = new HashSet<string>();
    /// <summary>MTG Arena card ids → cards; empty for indexes built before arena-ids.bin existed.</summary>
    public ArenaIdMap ArenaIds { get; private set; } = ArenaIdMap.Empty;
    public string? DataDir { get; private set; }
    public string? Error { get; private set; }

    private string[] _searchKeys = [];
    private Card[] _searchCards = [];

    // Set once everything above is: the index can arrive from a build while requests are served.
    private volatile bool _ready;

    public bool IsReady => _ready;

    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _buildLock = new();
    private Task? _building;
    private volatile IndexBuildDto? _build;

    /// <summary>The build of the index this server runs because it started without one: its step and progress, or why it failed; null when none runs.</summary>
    public IndexBuildDto? Build => _build;

    private Task<CardTexts>? _texts;

    /// <summary>The cards' rules text, read on first use (only the Claude features need it); empty for indexes built without it.</summary>
    public Task<CardTexts> TextsAsync()
    {
        if (DataDir is null || Manifest is null) return Task.FromResult(CardTexts.Empty);
        return _texts ??= IndexFiles.LoadTextsAsync(DataDir, Manifest);
    }

    /// <summary>
    /// Cards for a search box: every word of the query must appear somewhere in the card's name, type line or rules text, in any
    /// order and anywhere inside a word ("cat lifel" finds Cats with lifelink); letters and digits only, case-insensitive.
    /// The exact name first, then names holding every word (those starting with the query, or with a word starting with it, first),
    /// then cards found through their type line or text; the most played cards (EDHREC rank) first within each group.
    /// </summary>
    /// <param name="limit">Cards to return, starting at <paramref name="offset"/>; the total says how many matched.</param>
    /// <param name="keep">When given, only cards it accepts are searched (the cards the user owns, say).</param>
    public async Task<CardSearchPage> SearchCardsAsync(string query, int limit, int offset = 0, Func<Card, bool>? keep = null)
    {
        var key = NameKey.Normalize(query);
        if (key.Length == 0 || limit <= 0) return CardSearchPage.Empty;
        var words = key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        var texts = await SearchTextsAsync();
        var wordStart = " " + key;
        var exact = new List<Card>();
        var starts = new List<Card>();
        var named = new List<Card>();
        var described = new List<Card>();
        // One pass over some 30k names and texts: a few milliseconds.
        for (var i = 0; i < _searchKeys.Length; i++)
        {
            if (keep is not null && !keep(_searchCards[i])) continue;
            var name = _searchKeys[i];
            if (name == key)
            {
                exact.Add(_searchCards[i]);
                continue;
            }
            var inName = true;
            var found = true;
            foreach (var word in words)
            {
                if (name.Contains(word, StringComparison.Ordinal)) continue;
                inName = false;
                if (texts.Length > i && texts[i].Contains(word, StringComparison.Ordinal)) continue;
                found = false;
                break;
            }
            if (!found) continue;
            if (!inName) described.Add(_searchCards[i]);
            else if (name.StartsWith(key, StringComparison.Ordinal) || name.Contains(wordStart, StringComparison.Ordinal)) starts.Add(_searchCards[i]);
            else named.Add(_searchCards[i]);
        }
        var ordered = exact.Concat(ByPopularity(starts)).Concat(ByPopularity(named)).Concat(ByPopularity(described));
        return new CardSearchPage(ordered.Skip(Math.Max(0, offset)).Take(limit).ToList(), exact.Count + starts.Count + named.Count + described.Count);

        static IEnumerable<Card> ByPopularity(List<Card> cards) => cards.OrderBy(c => c.PopularityKey).ThenBy(c => c.Name, StringComparer.Ordinal);
    }

    private Task<string[]>? _searchTexts;

    /// <summary>Type line and rules text of each searchable card, normalized like names; built on the first search.</summary>
    private Task<string[]> SearchTextsAsync() => _searchTexts ??= BuildSearchTextsAsync();

    private async Task<string[]> BuildSearchTextsAsync()
    {
        var texts = await TextsAsync();
        var cards = _searchCards;
        var keys = new string[cards.Length];
        for (var i = 0; i < cards.Length; i++) keys[i] = NameKey.Normalize(cards[i].TypeLine + " " + texts.Get(cards[i].Id));
        return keys;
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
        if (await LoadAsync(cancellationToken) || StartBuild()) return;
        Error ??= "No card index found. Run: dotnet run --project src/DeckBuilder.Cli -- data build --out src/DeckBuilder.Api/App_Data/index";
        _logger.LogWarning("{Error}", Error);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        if (_building is { } building) await building.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// Builds the index from Scryfall's card data in the background and loads it (some 80 MB to download, then half a minute of work),
    /// unless one is loaded or being built. False when no build runs: the index is loaded, or Index:Build is false, which leaves building
    /// it to `deckbuilder data build`. Index:BulkFile builds from a Scryfall default-cards file on disk instead of downloading one.
    /// </summary>
    public bool StartBuild()
    {
        if (!_configuration.GetValue("Index:Build", true)) return false;
        lock (_buildLock)
        {
            if (IsReady) return false;
            if (_building is { IsCompleted: false }) return true;
            Error = "The card index is being built.";
            _build = new IndexBuildDto("download", 0, 0);
            _building = Task.Run(() => BuildAsync(_stopping.Token));
            return true;
        }
    }

    private async Task BuildAsync(CancellationToken ct)
    {
        // Into the first place the index is looked for: Index:Path, else App_Data/index. The download waits inside it until the
        // index is written, so a failed build can start again from it.
        var outDir = Candidates().First();
        var cacheDir = Path.Combine(outDir, "scryfall-cache");
        var bulkFile = _configuration["Index:BulkFile"];
        try
        {
            _logger.LogInformation("No card index: building one from Scryfall's card data into {Path}", outDir);
            await new IndexBuilder(new BuildOptions
            {
                OutDir = outDir,
                CacheDir = cacheDir,
                LocalBulkFiles = string.IsNullOrWhiteSpace(bulkFile) ? null : new Dictionary<string, string> { ["default_cards"] = Path.GetFullPath(bulkFile, _environment.ContentRootPath) },
                Progress = p => _build = new IndexBuildDto(p.Step == BuildStep.Download ? "download" : "build", p.Bytes, p.TotalBytes),
            }, new LogWriter(_logger)).RunAsync(ct);
            if (!await LoadAsync(ct)) throw new InvalidDataException(Error);
            _build = null;
            try { Directory.Delete(cacheDir, recursive: true); } catch (IOException) { }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The card index could not be built");
            Error = $"The card index could not be built: {ex.Message}";
            _build = (_build ?? new IndexBuildDto("download", 0, 0)) with { Error = ex.Message };
        }
    }

    /// <summary>Loads the first readable index of the places it is looked for; false when there is none.</summary>
    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        foreach (var candidate in Candidates())
        {
            if (!File.Exists(Path.Combine(candidate, "manifest.json"))) continue;
            try
            {
                var (manifest, document, meta) = await IndexFiles.ReadAsync(candidate, ct);
                var index = CardIndex.Build(document, meta);
                var idsPath = Path.Combine(candidate, manifest.PrintingIds.Path);
                if (File.Exists(idsPath)) index.SetPrintingIds(await File.ReadAllBytesAsync(idsPath, ct));
                var arenaIds = await IndexFiles.LoadArenaIdsAsync(candidate, manifest, ct);
                BuildSearch(index);
                Manifest = manifest;
                Document = document;
                Index = index;
                Sets = manifest.Sets.ToHashSet(StringComparer.Ordinal);
                ArenaIds = arenaIds;
                DataDir = candidate;
                Error = null;
                _ready = true;
                _logger.LogInformation("Card index {Version} loaded from {Path}: {Count} cards, {ArenaCount} Arena ids", manifest.Version, candidate, index.Cards.Length, arenaIds.Count);
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                Error = $"Card index at {candidate} could not be read: {ex.Message}";
                _logger.LogError(ex, "Card index at {Path} could not be read", candidate);
            }
        }
        return false;
    }

    /// <summary>The build's progress lines, as log entries.</summary>
    private sealed class LogWriter(ILogger logger) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => logger.LogInformation("{Line}", value);
    }

    /// <summary>Index:Path when it is set, and nothing else; otherwise App_Data/index, then the folders of hand-built indexes.</summary>
    private IEnumerable<string> Candidates()
    {
        var configured = _configuration["Index:Path"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            yield return Path.GetFullPath(configured, _environment.ContentRootPath);
            yield break;
        }
        yield return Path.Combine(_environment.ContentRootPath, "App_Data", "index");
        yield return Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "..", "artifacts", "data"));
        yield return Path.GetFullPath(Path.Combine(_environment.ContentRootPath, "..", "DeckBuilder.Web", "wwwroot", "data"));
    }
}
