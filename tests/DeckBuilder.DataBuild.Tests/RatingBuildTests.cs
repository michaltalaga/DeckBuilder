using System.Text.Json;
using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Rating;

namespace DeckBuilder.DataBuild.Tests;

public class ProducedColorsTests
{
    private static Color Produced(string listed, string oracle, bool land = true) => CardProcessor.ProducedColors(Colors.Parse(listed), [oracle], land);

    [Fact]
    public void CommanderLandsMakeNothingInSixtyCardDecks()
    {
        Assert.Equal(Color.None, Produced("WUBRG", "{T}: Add one mana of any color in your commander's color identity."));
    }

    [Fact]
    public void OneChosenColorIsNoFixing()
    {
        Assert.Equal(Color.None, Produced("WUBRG", "This land enters tapped. As it enters, choose a color.\n{T}: Add one mana of the chosen color."));
        // Thriving lands make their own color or the chosen one: a real dual.
        Assert.Equal(Colors.Parse("WUBRG"), Produced("WUBRG", "This land enters tapped. As it enters, choose a color other than black.\n{T}: Add {B} or one mana of the chosen color."));
    }

    [Fact]
    public void RestrictedManaCountsOnlyItsFreePart()
    {
        Assert.Equal(Color.None, Produced("WUBRG", "As this land enters, choose a creature type.\n{T}: Add {C}.\n{T}: Add one mana of any color. Spend this mana only to cast a creature spell of the chosen type, and that spell can't be countered."));
        Assert.Equal(Color.R, Produced("R", "{T}: Add {R}.\n{2}{R}, {T}: Add {R}{R}. Spend this mana only to cast Dragon spells."));
    }

    [Fact]
    public void ColorsOnlyAPaidAbilityMakesAreNoSource()
    {
        Assert.Equal(Color.None, Produced("WUBRG", "When this land enters, surveil 1.\n{T}: Add {C}.\n{1}, {T}: Add one mana of any color."));
        // A pain land's colors cost life, not mana: they count.
        Assert.Equal(Colors.Parse("RW"), Produced("RW", "{T}: Add {C}.\n{T}: Add {R} or {W}. This land deals 1 damage to you."));
        // City of Brass makes every color for free.
        Assert.Equal(Colors.Parse("WUBRG"), Produced("WUBRG", "Whenever this land becomes tapped, it deals 1 damage to you.\n{T}: Add one mana of any color."));
    }

    [Fact]
    public void LeavesOrdinaryLandsAndSpellsAlone()
    {
        Assert.Equal(Colors.Parse("WB"), Produced("WB", "{T}: Add {W} or {B}."));
        Assert.Equal(Colors.Parse("WUBRG"), Produced("WUBRG", "{T}: Add one mana of any color in your commander's color identity.", land: false));
    }
}

public class CardRatingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ratings-test-").FullName;
    private static readonly ArchetypeDefinition[] Archetypes = ConfigLoader.Load(TestPaths.ConfigDir).Archetypes;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ProcessedCard Card(string name, string oracleId, string typeLine = "Creature — Vampire", params FaceData[] faces) => new()
    {
        OracleId = oracleId,
        Name = name,
        PrimaryManaCost = "{1}{B}",
        Cmc = 2,
        EffectiveMv = 2,
        Types = TypeLineParser.ParseTypes(typeLine),
        TypeLine = typeLine,
        Colors = Color.B,
        Identity = Color.B,
        Produced = Color.None,
        LegalityMask = 0,
        Rarity = Rarity.Common,
        Power = 1,
        Toughness = 1,
        EdhrecRank = 0,
        Layout = Layout.Normal,
        Faces = faces.Length > 0 ? faces : [new FaceData { Name = name, ManaCost = "{1}{B}", TypeLine = typeLine, OracleText = "Whenever another creature dies, you gain 1 life.", Power = 1, Toughness = 1, Colors = Color.B }],
        Keywords = [],
        CanonicalPrintingId = "",
        Set = "tst",
        CollectorNumber = "1",
        ImageSmall = null,
    };

    private static JsonElement Answer(params (string Name, double Rating, int Fit)[] cards)
    {
        var json = JsonSerializer.Serialize(new
        {
            cards = cards.Select(c => new { name = c.Name, rating = c.Rating, fit = Archetypes.ToDictionary(a => a.Id, _ => c.Fit) }),
        });
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void PromptListsEveryArchetypeAndCardFace()
    {
        var system = RatingPrompt.System(Archetypes);
        Assert.All(Archetypes, a => Assert.Contains("- " + a.Id + ": ", system));
        var schema = JsonDocument.Parse(RatingPrompt.Schema(Archetypes)).RootElement;
        var fit = schema.GetProperty("properties").GetProperty("cards").GetProperty("items").GetProperty("properties").GetProperty("fit");
        Assert.Equal(Archetypes.Length, fit.GetProperty("required").GetArrayLength());

        var text = RatingPrompt.Cards([Card("Blood Artist", "o1")]);
        Assert.Contains("## Blood Artist\n{1}{B} Creature — Vampire 1/1\nWhenever another creature dies", text);
    }

    [Fact]
    public void ParsesAnswersByNameClampsScoresAndReportsMissingCards()
    {
        ProcessedCard[] batch = [Card("Blood Artist", "o1"), Card("Fire // Ice", "o2"), Card("Zulaport Cutthroat", "o3")];
        var (rated, missing) = CardRater.ParseAnswer(Answer(("blood artist", 6.4, 12), ("Fire", 7, 3)), batch, Archetypes, "opus");
        Assert.Equal(2, rated.Count);
        var artist = rated.Single(r => r.OracleId == "o1");
        Assert.Equal("Blood Artist", artist.Name);
        Assert.Equal(6, artist.Rating);
        Assert.All(artist.Fit.Values, v => Assert.Equal(10, v));
        Assert.Equal("opus", artist.Model);
        Assert.Contains(rated, r => r.Name == "Fire // Ice");
        Assert.Equal(["Zulaport Cutthroat"], missing);
    }

    [Fact]
    public void RatingsFileRoundTripsSortedByName()
    {
        var path = Path.Combine(_dir, RatingsFile.FileName);
        RatingsFile.Save(path,
        [
            new CardRating { OracleId = "b", Name = "Zulaport Cutthroat", Rating = 5, Fit = new() { ["aristocrats"] = 9 } },
            new CardRating { OracleId = "a", Name = "Blood Artist", Rating = 5, Fit = new() { ["aristocrats"] = 10 } },
        ]);
        var lines = File.ReadAllLines(path);
        Assert.StartsWith("{\"oracleId\":\"a\",\"name\":\"Blood Artist\"", lines[0]);
        var loaded = RatingsFile.Load(path);
        Assert.Equal(10, loaded["a"].Fit["aristocrats"]);
        Assert.Null(loaded["a"].Model);
    }

    [Fact]
    public async Task RatesInBatchesSavesAfterEachAndSkipsRatedCards()
    {
        var cards = Enumerable.Range(1, 5).Select(i => Card("Card " + i, "o" + i)).ToList();
        var calls = new List<string>();
        Task<JsonElement> Ask(string input, CancellationToken ct)
        {
            lock (calls) calls.Add(input);
            var names = cards.Where(c => input.Contains("## " + c.Name + "\n")).Select(c => (c.Name, 5.0, 4)).ToArray();
            return Task.FromResult(Answer(names));
        }

        var options = new RateOptions { ConfigDir = _dir, CacheDir = _dir, BatchSize = 2, Parallel = 2, Model = "opus" };
        var report = await new CardRater(options, TextWriter.Null).RunAsync(cards, Archetypes, Ask, default);
        Assert.Equal(5, report.Rated);
        Assert.Equal(3, calls.Count);
        Assert.Equal(5, RatingsFile.Load(RatingsFile.PathIn(_dir)).Count);

        var again = await new CardRater(options, TextWriter.Null).RunAsync(cards, Archetypes, Ask, default);
        Assert.Equal(5, again.AlreadyRated);
        Assert.Equal(0, again.Queued);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public async Task StopsOnAFatalCliErrorAndKeepsWhatWasRated()
    {
        var cards = Enumerable.Range(1, 6).Select(i => Card("Card " + i, "o" + i)).ToList();
        var first = true;
        Task<JsonElement> Ask(string input, CancellationToken ct)
        {
            lock (cards)
            {
                if (!first) throw new ClaudeCliException("Failed to authenticate", fatal: true);
                first = false;
            }
            var names = cards.Where(c => input.Contains("## " + c.Name + "\n")).Select(c => (c.Name, 5.0, 4)).ToArray();
            return Task.FromResult(Answer(names));
        }

        var options = new RateOptions { ConfigDir = _dir, CacheDir = _dir, BatchSize = 2, Parallel = 1 };
        var report = await new CardRater(options, TextWriter.Null).RunAsync(cards, Archetypes, Ask, default);
        Assert.Equal("Failed to authenticate", report.StoppedBecause);
        Assert.Equal(2, report.Rated);
        Assert.Equal(2, RatingsFile.Load(RatingsFile.PathIn(_dir)).Count);
    }

    [Fact]
    public void SelectsCollectionCardsByNameFaceOrArenaIdWithoutBasics()
    {
        var face = new FaceData { Name = "Fire", ManaCost = "{1}{R}", TypeLine = "Instant", OracleText = "", Power = -1, Toughness = -1, Colors = Color.R };
        var ice = new FaceData { Name = "Ice", ManaCost = "{1}{U}", TypeLine = "Instant", OracleText = "", Power = -1, Toughness = -1, Colors = Color.U };
        var pool = new CardRater.CardPool(
            [Card("Blood Artist", "o1"), Card("Fire // Ice", "o2", "Instant // Instant", face, ice), Card("Swamp", "o3", "Basic Land — Swamp"), Card("Opt", "o4", "Instant")],
            ["o1", "o2", "o3", "o4"],
            new Dictionary<int, string> { [123] = "o4" });
        var rows = new List<CollectionRow>
        {
            new(1, "blood artist", 2, null, null, null, Finish.Unknown, null),
            new(2, "Ice", 1, null, null, null, Finish.Unknown, null),
            new(3, "Swamp", 20, null, null, null, Finish.Unknown, null),
            new(4, "", 1, null, null, null, Finish.Unknown, null, ArenaId: 123),
        };
        Assert.Equal(["Blood Artist", "Fire // Ice", "Opt"], CardRater.SelectCandidates(pool, rows).Select(c => c.Name));
        Assert.Equal(3, CardRater.SelectCandidates(pool, null).Count);
    }
}

public class ClaudeCliTests
{
    [Fact]
    public void ReadsTheStructuredAnswer()
    {
        var answer = ClaudeCli.Parse("""{"type":"result","is_error":false,"result":"","structured_output":{"cards":[]}}""", "");
        Assert.Equal(JsonValueKind.Array, answer.GetProperty("cards").ValueKind);
    }

    [Fact]
    public void FallsBackToJsonInTheResultText()
    {
        var answer = ClaudeCli.Parse("""{"type":"result","is_error":false,"result":"```json\n{\"cards\":[{\"name\":\"Opt\"}]}\n```"}""", "");
        Assert.Equal("Opt", answer.GetProperty("cards")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void SignInAndUsageErrorsAreFatal()
    {
        var auth = Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("""{"is_error":true,"result":"Failed to authenticate: OAuth session expired and could not be refreshed"}""", ""));
        Assert.True(auth.Fatal);
        var other = Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("""{"is_error":true,"result":"Overloaded"}""", ""));
        Assert.False(other.Fatal);
        Assert.False(Assert.Throws<ClaudeCliException>(() => ClaudeCli.Parse("not json", "boom")).Fatal);
    }
}
