using System.Diagnostics;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Build;

public sealed class BuildOptions
{
    public required string OutDir { get; init; }
    public required string CacheDir { get; init; }
    public bool Force { get; init; }
    public bool Offline { get; init; }
    public bool KeepOld { get; init; }
    /// <summary>Optional local bulk files (tests, offline builds): type → path.</summary>
    public Dictionary<string, string>? LocalBulkFiles { get; init; }
    public string? ScryfallUpdatedAt { get; init; }
    /// <summary>Told how the build goes: the bulk file's bytes as it downloads, then that the index is being built.</summary>
    public Action<BuildProgress>? Progress { get; init; }
}

public enum BuildStep
{
    Download,
    Index,
}

/// <summary>The step a build is at; while downloading, the bytes received so far and the file's size in the Scryfall listing.</summary>
public sealed record BuildProgress(BuildStep Step, long Bytes = 0, long TotalBytes = 0);

public sealed class BuildReport
{
    public string Version { get; set; } = "";
    public int PrintingsSeen { get; set; }
    public int Cards { get; set; }
    public Dictionary<string, int> Skipped { get; set; } = new();
    public int ImageUrlMismatches { get; set; }
    public int ImageUrlChecked { get; set; }
    /// <summary>MTG Arena card ids mapped to an indexed card, and how many of them are "A-" rebalances mapped by name.</summary>
    public int ArenaIds { get; set; }
    public int ArenaIdsFromRebalanced { get; set; }
    public TimeSpan Elapsed { get; set; }
}

/// <summary>Builds the static card index from Scryfall's bulk card data.</summary>
public sealed class IndexBuilder
{
    private static readonly Regex ImagePattern = new(@"^https://cards\.scryfall\.io/small/(front|back)/([0-9a-f])/([0-9a-f])/([0-9a-f-]{36})\.jpg", RegexOptions.CultureInvariant);

    private readonly BuildOptions _options;
    private readonly TextWriter _log;

    public IndexBuilder(BuildOptions options, TextWriter log)
    {
        _options = options;
        _log = log;
    }

    public async Task<BuildReport> RunAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var report = new BuildReport();

        string cardsPath;
        var updatedAt = _options.ScryfallUpdatedAt ?? "";
        if (_options.LocalBulkFiles is { } local)
        {
            cardsPath = local["default_cards"];
        }
        else
        {
            using var http = new HttpClient();
            var client = new ScryfallBulkClient(http, _options.CacheDir, _log);
            var listing = _options.Offline ? null : await client.TryGetListingAsync(ct);
            var size = listing?.Data.FirstOrDefault(d => d.Type == "default_cards")?.CompressedSize ?? 0;
            Action<long>? downloaded = _options.Progress is { } progress ? bytes => progress(new BuildProgress(BuildStep.Download, bytes, size)) : null;
            var cards = await client.EnsureAsync("default_cards", listing, _options.Force, _options.Offline, ct, downloaded);
            cardsPath = cards.Path;
            updatedAt = cards.UpdatedAt;
        }
        _options.Progress?.Invoke(new BuildProgress(BuildStep.Index));

        var processor = new CardProcessor();
        await foreach (var card in JsonlReader.ReadAsync(cardsPath, ScryfallJsonContext.Default.ScryfallCard, ct))
        {
            processor.Add(card);
            if (processor.PrintingsSeen % 25000 == 0) _log.WriteLine($"  read {processor.PrintingsSeen} printings...");
        }
        var cardsList = processor.Finish();
        report.PrintingsSeen = processor.PrintingsSeen;
        report.Cards = cardsList.Count;
        report.Skipped = processor.Skipped;
        _log.WriteLine($"cards: {cardsList.Count} playable oracle cards from {processor.PrintingsSeen} printings");

        foreach (var card in cardsList)
        {
            if (card.ImageSmall is not { } img) continue;
            report.ImageUrlChecked++;
            var m = ImagePattern.Match(img);
            if (!m.Success || !string.Equals(m.Groups[4].Value, card.CanonicalPrintingId, StringComparison.OrdinalIgnoreCase)) report.ImageUrlMismatches++;
        }
        if (report.ImageUrlChecked > 0 && report.ImageUrlMismatches > report.ImageUrlChecked / 200)
            throw new InvalidOperationException($"Scryfall image URL pattern changed: {report.ImageUrlMismatches} of {report.ImageUrlChecked} canonical printings do not match.");

        var meta = new IndexMeta
        {
            ScryfallUpdatedAt = updatedAt,
            BuiltAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            Formats = Formats.Keys,
        };
        var arenaIds = IndexWriter.BuildArenaIds(cardsList, processor.ArenaPrintings, out var viaRebalanced);
        report.ArenaIds = arenaIds.Count;
        report.ArenaIdsFromRebalanced = viaRebalanced;
        _log.WriteLine($"arena: {arenaIds.Count} Arena card ids mapped, {viaRebalanced} of them rebalanced \"A-\" cards mapped to their paper card");
        var written = await IndexWriter.WriteAsync(_options.OutDir, cardsList, processor.Sets, arenaIds, meta, _options.KeepOld, ct);
        report.Version = written.Version;
        report.Elapsed = watch.Elapsed;
        _log.WriteLine($"index {written.Version} written to {written.VersionDir} in {watch.Elapsed.TotalSeconds:F1}s");
        return report;
    }
}
