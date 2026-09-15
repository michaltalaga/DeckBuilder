using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Tests;

public class JsonlReaderTests
{
    private const string Line = "{\"id\":\"1\",\"slug\":\"a\"}";

    [Fact]
    public async Task ReadsPlainGzippedAndArrayFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "deckbuilder-jsonl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var plain = Path.Combine(dir, "plain.jsonl");
            await File.WriteAllTextAsync(plain, Line + "\n" + Line + "\n");
            var gz = Path.Combine(dir, "gz.jsonl.gz");
            await using (var file = File.Create(gz))
            await using (var zip = new GZipStream(file, CompressionLevel.Fastest))
            {
                var bytes = Encoding.UTF8.GetBytes(Line + "\n" + Line + "\n" + Line + "\n");
                await zip.WriteAsync(bytes);
            }
            var array = Path.Combine(dir, "array.json");
            await File.WriteAllTextAsync(array, "[" + Line + "," + Line + "]");

            Assert.Equal(2, await Count(plain));
            Assert.Equal(3, await Count(gz));
            Assert.Equal(2, await Count(array));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        static async Task<int> Count(string path)
        {
            var n = 0;
            await foreach (var _ in JsonlReader.ReadAsync(path, ScryfallJsonContext.Default.ScryfallTagHeader)) n++;
            return n;
        }
    }
}

public class IndexBuildTests : IAsyncLifetime
{
    private string _outDir = "";
    private BuildReport _report = new();
    private CardIndex _index = null!;
    private IndexManifest _manifest = null!;

    public async Task InitializeAsync()
    {
        _outDir = Path.Combine(Path.GetTempPath(), "deckbuilder-index-" + Guid.NewGuid().ToString("N"));
        _report = await Build(_outDir);
        _index = await IndexFiles.LoadAsync(_outDir);
        _manifest = await IndexFiles.ReadManifestAsync(_outDir);
    }

    public Task DisposeAsync()
    {
        if (Directory.Exists(_outDir)) Directory.Delete(_outDir, recursive: true);
        return Task.CompletedTask;
    }

    private static Task<BuildReport> Build(string outDir) => new IndexBuilder(new BuildOptions
    {
        OutDir = outDir,
        CacheDir = Path.Combine(outDir, "cache"),
        ConfigDir = TestPaths.ConfigDir,
        LocalBulkFiles = new Dictionary<string, string>
        {
            ["default_cards"] = Path.Combine(TestPaths.FixturesDir, "mini-default-cards.jsonl"),
            ["oracle_tags"] = Path.Combine(TestPaths.FixturesDir, "mini-oracle-tags.jsonl"),
        },
        ScryfallUpdatedAt = "2026-09-14T00:00:00Z",
    }, TextWriter.Null).RunAsync(CancellationToken.None);

    private Card Card(string name) => Assert.Single(_index.FindByName(NameKey.Normalize(name)));

    [Fact]
    public void KeepsOnlyPlayableCardsOnceEach()
    {
        Assert.Equal(20, _report.PrintingsSeen);
        Assert.Equal(12, _report.Cards);
        Assert.Equal(12, _index.Cards.Length);
        Assert.Empty(_index.FindByName("goblin"));
        Assert.Empty(_index.FindByName("oracle of the alpha"));
        Assert.Empty(_index.FindByName("a lightning bolt"));
        Assert.Empty(_index.FindByName("chicken egg"));
        Assert.Equal(1, _report.Skipped["layout:token"]);
        Assert.Equal(2, _report.Skipped["set-type:alchemy"]);
        Assert.Equal(1, _report.Skipped["set-type:funny"]);
        Assert.Equal(0, _report.ImageUrlMismatches);
    }

    [Fact]
    public void PicksTheNewestRegularPrintingAsCanonical()
    {
        var bolt = Card("Lightning Bolt");
        Assert.Equal("2x2", bolt.Set);
        Assert.Equal("117", bolt.CollectorNumber);
        Assert.Equal("aaaaaaaa-0000-0000-0000-000000000002", bolt.CanonicalPrintingId);
        Assert.Equal(120, bolt.EdhrecRank);
        Assert.True(bolt.IsLegal(Format.Modern));
        Assert.False(bolt.IsLegal(Format.Standard));
    }

    [Fact]
    public void DerivesFacesAndManaValues()
    {
        var fire = Card("Fire // Ice");
        Assert.Equal(Layout.Split, fire.Layout);
        Assert.Equal(2, fire.EffectiveMv);
        Assert.Equal(4, fire.Cmc);
        Assert.Equal(2, fire.Faces.Length);
        Assert.Equal(Color.R | Color.U, fire.Colors);
        Assert.Single(_index.FindByFaceName("ice"));

        var giant = Card("Bonecrusher Giant // Stomp");
        Assert.True(giant.IsCreature);
        Assert.Equal(3, giant.EffectiveMv);
        Assert.Equal(4, giant.Power);
        Assert.False(giant.HasBackFace);

        var delver = Card("Delver of Secrets // Insectile Aberration");
        Assert.True(delver.HasBackFace);
        Assert.Equal(1, delver.EffectiveMv);

        var changeling = Card("Amoeboid Changeling");
        Assert.True(changeling.IsChangeling);
        Assert.True(changeling.HasSubtype("Elf"));

        var plains = Card("Plains");
        Assert.True(plains.IsBasicLand);
        Assert.Same(plains, _index.Basics[Color.W]);
    }

    [Fact]
    public void MergesRuleAndTaggerTags()
    {
        Assert.True(_index.TryGetTagId("sac-outlet", out var sac));
        Assert.True(_index.TryGetTagId("removal-creature", out var removal));
        Assert.True(_index.TryGetTagId("board-wipe", out var wipe));
        Assert.True(_index.TryGetTagId("dies-trigger", out var dies));
        Assert.True(_index.TryGetTagId("elf-payoff", out var elf));

        var seer = Card("Viscera Seer").GetTag(sac);
        Assert.NotNull(seer);
        Assert.Equal(TagSource.Rule | TagSource.Tagger, seer.Value.Sources);
        Assert.True(seer.Value.RuleId > 0);

        var blade = Card("Doom Blade").GetTag(removal);
        Assert.Equal(TagSource.Rule | TagSource.Tagger, blade!.Value.Sources);

        // Weak taggings are ignored: Lightning Bolt's removal tag comes from the rule only.
        var bolt = Card("Lightning Bolt").GetTag(removal);
        Assert.Equal(TagSource.Rule, bolt!.Value.Sources);

        Assert.Equal(TagSource.Rule | TagSource.Tagger, Card("Wrath of God").GetTag(wipe)!.Value.Sources);
        Assert.Equal(TagSource.Rule | TagSource.Tagger, Card("Blood Artist").GetTag(dies)!.Value.Sources);

        // Tagger-only tag: Llanowar Elves is not an Elf payoff by rule, but the community says typal-elf.
        var elves = Card("Llanowar Elves").GetTag(elf);
        Assert.Equal(TagSource.Tagger, elves!.Value.Sources);
        Assert.Equal(0, elves.Value.RuleId);
        Assert.DoesNotContain(_report.UnknownSlugs, s => s is "sacrifice-outlet" or "removal-creature");
    }

    [Fact]
    public async Task WritesShardsAndManifestAndIsDeterministic()
    {
        Assert.Contains("m10", _manifest.Sets);
        Assert.Contains("2x2", _manifest.Sets);
        Assert.DoesNotContain("tm20", _manifest.Sets);
        var lookup = new FilePrintingLookup(_outDir, _manifest);
        Assert.True(lookup.TryResolve("m10", "146", out var cardId, out var printingId));
        Assert.Equal("Lightning Bolt", _index.Cards[cardId].Name);
        Assert.Equal("aaaaaaaa-0000-0000-0000-000000000001", printingId);
        Assert.False(lookup.TryResolveId("aaaaaaaa-0000-0000-0000-000000000003", out _), "ids resolve only through loaded shards");
        lookup.Preload(["pm10"]);
        Assert.True(lookup.TryResolveId("aaaaaaaa-0000-0000-0000-000000000003", out var promoId));
        Assert.Equal(cardId, promoId);

        var second = Path.Combine(Path.GetTempPath(), "deckbuilder-index-" + Guid.NewGuid().ToString("N"));
        try
        {
            var report = await Build(second);
            Assert.Equal(_report.Version, report.Version);
            var a = await File.ReadAllBytesAsync(Path.Combine(_outDir, _manifest.Cards.Path));
            var b = await File.ReadAllBytesAsync(Path.Combine(second, _manifest.Cards.Path));
            Assert.Equal(a, b);
        }
        finally
        {
            Directory.Delete(second, recursive: true);
        }

        var manifestJson = await File.ReadAllTextAsync(Path.Combine(_outDir, "manifest.json"));
        using var doc = JsonDocument.Parse(manifestJson);
        Assert.Equal(_report.Version, doc.RootElement.GetProperty("version").GetString());
    }

    [Fact]
    public async Task WritesArenaIdsIncludingRebalancedNames()
    {
        Assert.Equal("arena-ids.bin", Path.GetFileName(_manifest.ArenaIds.Path));
        Assert.Equal(4, _report.ArenaIds);
        Assert.Equal(1, _report.ArenaIdsFromRebalanced);
        var arenaIds = await IndexFiles.LoadArenaIdsAsync(_outDir, _manifest);
        Assert.Equal(4, arenaIds.Count);
        var bolt = Card("Lightning Bolt");
        Assert.True(arenaIds.TryResolve(70001, out var first));
        Assert.Equal(bolt.Id, first);
        Assert.True(arenaIds.TryResolve(70002, out var second));
        Assert.Equal(bolt.Id, second);
        // "A-Lightning Bolt" is an Alchemy rebalance: owning it on Arena means owning the paper card.
        Assert.True(arenaIds.TryResolve(70003, out var rebalanced));
        Assert.Equal(bolt.Id, rebalanced);
        Assert.True(arenaIds.TryResolve(70005, out var giant));
        Assert.Equal(Card("Bonecrusher Giant // Stomp").Id, giant);
        // An Alchemy-only card with no paper counterpart stays unmapped.
        Assert.False(arenaIds.TryResolve(70004, out _));
    }
}
