using DeckBuilder.Core.Index;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.Api.Engine;

/// <summary>Loads the card index once at startup and keeps it in memory for lookups. The deck engine itself runs in the browser.</summary>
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
    private string[] _searchNames = [];

    public bool IsReady => Index is not null && Document is not null && Lookup is not null && Manifest is not null;

    /// <summary>Card names starting with the query (letters and digits only, case-insensitive), in name order.</summary>
    public IReadOnlyList<string> SearchNames(string query, int limit)
    {
        var key = DeckBuilder.Core.Matching.NameKey.Normalize(query);
        if (key.Length == 0 || limit <= 0) return [];
        var keys = _searchKeys;
        var lo = 0;
        var hi = keys.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (string.CompareOrdinal(keys[mid], key) < 0) lo = mid + 1;
            else hi = mid;
        }
        var result = new List<string>(limit);
        for (var i = lo; i < keys.Length && result.Count < limit && keys[i].StartsWith(key, StringComparison.Ordinal); i++)
            result.Add(_searchNames[i]);
        return result;
    }

    private void BuildSearch(CardIndex index)
    {
        var entries = index.Cards
            .Select(c => c.Name)
            .Distinct(StringComparer.Ordinal)
            .Select(n => (Key: DeckBuilder.Core.Matching.NameKey.Normalize(n), Name: n))
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToArray();
        _searchKeys = entries.Select(e => e.Key).ToArray();
        _searchNames = entries.Select(e => e.Name).ToArray();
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
