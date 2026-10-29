using System.Text.Json;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Llm;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Tests;

/// <summary>A blue-black card pool of eleven spells, a red card, a tapped dual land and an unowned rare, with a collection owning most of it.</summary>
public static class Dimir
{
    public static TestIndex Build() => Synthetic.Build(
        Synthetic.Card("Opt", "{U}", "Instant", "Scry 1. Draw a card."),
        Synthetic.Card("Stab", "{B}", "Instant", "Destroy target creature with mana value 2 or less."),
        Synthetic.Card("Cave Bat", "{1}{B}", "Creature — Bat", "Flying, lifelink", power: 1, toughness: 1),
        Synthetic.Card("Looter", "{1}{U}", "Creature — Human Wizard", "{T}: Draw a card, then discard a card.", power: 1, toughness: 2),
        Synthetic.Card("Murder", "{1}{B}{B}", "Instant", "Destroy target creature."),
        Synthetic.Card("Refute", "{1}{U}{U}", "Instant", "Counter target spell. Draw a card, then discard a card."),
        Synthetic.Card("Terror", "{6}{U}", "Creature — Serpent", "This spell costs {1} less to cast for each instant and sorcery card in your graveyard.", power: 5, toughness: 5),
        Synthetic.Card("Drain", "{2}{U}{B}", "Sorcery", "Target player loses 3 life and you gain 3 life. Draw a card."),
        Synthetic.Card("Nighthawk", "{1}{B}{B}", "Creature — Vampire", "Flying, deathtouch, lifelink", power: 2, toughness: 3),
        Synthetic.Card("Divination", "{2}{U}", "Sorcery", "Draw two cards."),
        Synthetic.Card("Wurm", "{3}{B}{B}{B}", "Creature — Wurm", "When this creature enters, creatures your opponents control get -2/-2 until end of turn.", power: 6, toughness: 5),
        Synthetic.Card("Bolt", "{R}", "Instant", "Bolt deals 3 damage to any target."),
        Synthetic.Card("Dismal Backwater", "", "Land", "This land enters tapped. / When this land enters, you gain 1 life. / {T}: Add {U} or {B}.", identity: "UB", produced: "UB"),
        Synthetic.Card("Bomb", "{2}{B}{B}", "Creature — Demon", "Flying. Whenever an opponent draws a card, they lose 2 life.", power: 4, toughness: 5, rarity: Rarity.Rare));

    public static Collection Owned(TestIndex t) => Synthetic.Collection(t.Index,
        ("Opt", 4), ("Stab", 4), ("Cave Bat", 4), ("Looter", 4), ("Murder", 4), ("Refute", 4), ("Terror", 3), ("Drain", 4), ("Nighthawk", 4),
        ("Divination", 4), ("Wurm", 1), ("Bolt", 4), ("Dismal Backwater", 4));

    /// <summary>The id a question gave a card: its line reads "c12 · … · Name …".</summary>
    public static string IdOf(string input, string name)
    {
        var m = Regex.Match(input, @"^(c\d+) · [^\n]*?· " + Regex.Escape(name) + @"( \{| ·|\n)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : throw new InvalidOperationException($"{name} is not in the question");
    }

    /// <summary>The 36 spells of a UB control deck as a design answer, with its card ids from the question.</summary>
    public static string Deck(string input, int lands = 24, params (string Name, int Copies)[] extra)
    {
        (string Name, int Copies)[] cards = [("Opt", 4), ("Stab", 4), ("Cave Bat", 4), ("Looter", 4), ("Murder", 4), ("Refute", 4), ("Terror", 3), ("Drain", 4), ("Nighthawk", 4), ("Divination", 1)];
        var items = cards.Concat(extra).Select(c => new
        {
            card = IdOf(input, c.Name),
            copies = c.Copies,
            roles = c.Name is "Opt" or "Stab" or "Cave Bat" or "Looter" ? new[] { "early", "interaction" } : c.Name is "Murder" or "Refute" ? ["interaction"] : new[] { "threat", "engine" },
            why = $"{c.Name} does its job.",
        });
        return JsonSerializer.Serialize(new
        {
            name = "Dimir Control",
            colors = "UB",
            pace = "control",
            plan = "Answer everything, then win with Terror.",
            engine = new[] { new { name = "Spells into Terror", enablers = new[] { IdOf(input, "Opt"), IdOf(input, "Stab") }, payoffs = new[] { IdOf(input, "Terror") }, how = "Spells in the graveyard make Terror cheap." } },
            lands,
            cards = items,
        });
    }
}

/// <summary>Answers like Claude would, from a function of the question; records every question.</summary>
public sealed class FakeClaude : ILanguageModel
{
    public List<(string System, string Schema, string Input)> Questions { get; } = new();

    public Func<string, string, int, string> Answer { get; set; } = (_, _, _) => "{}";

    public string Name => "fake";

    public string? Unavailable => null;

    public Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        Questions.Add((system, schema, input));
        return Task.FromResult(JsonDocument.Parse(Answer(schema, input, Questions.Count)).RootElement.Clone());
    }
}

public class ManaBaseTests
{
    private static readonly TestIndex T = Dimir.Build();

    [Fact]
    public void MovesBasicsToTheColorsShortOfWhatTheirSpellsWant()
    {
        // Twenty blue pips and four red: by pips red would get 4 of 23 basics. Bolt, a red one-drop, wants 10 sources and Refute 14 blue:
        // red takes basics from blue until they are one apart from what each wants.
        List<(Card, int)> spells = [(T["Opt"], 4), (T["Refute"], 4), (T["Divination"], 4), (T["Looter"], 4), (T["Bolt"], 4)];
        var mana = ManaBaseBuilder.Build(Color.U | Color.R, spells, [], 23, _ => false);
        Assert.Equal(23, mana.Count);
        Assert.Equal(9, mana.Basics[Color.R]);
        Assert.Equal(14, mana.Basics[Color.U]);
    }

    [Fact]
    public void SharesTheShortfallWhenTheLandsCannotMeetEveryColor()
    {
        // Refute wants 14 blue sources, Murder 14 black: 20 lands cannot give both, so both fall short by about the same.
        var mana = ManaBaseBuilder.Build(Color.U | Color.B, [(T["Refute"], 4), (T["Murder"], 4)], [], 20, _ => false);
        Assert.Equal(10, mana.Basics[Color.U]);
        Assert.Equal(10, mana.Basics[Color.B]);
    }

    [Fact]
    public void TakesOwnedDualsUpToTheTappedLandCapCountingTheOnesInTheDeck()
    {
        List<(Card, int)> spells = [(T["Opt"], 4), (T["Murder"], 4)];
        var dual = T["Dismal Backwater"];
        var full = ManaBaseBuilder.Build(Color.U | Color.B, spells, [(dual, 4)], 24, card => card.Id == dual.Id);
        Assert.Equal(4, full.Nonbasics.Single().Copies);
        var capped = ManaBaseBuilder.Build(Color.U | Color.B, spells, [(dual, 4)], 24, card => card.Id == dual.Id, inDeck: [(dual, 3)]);
        Assert.Equal(2, capped.Nonbasics.Single().Copies);
        var mono = ManaBaseBuilder.Build(Color.B, [(T["Murder"], 4)], [(dual, 4)], 24, _ => false);
        Assert.Empty(mono.Nonbasics);
        Assert.Equal(24, mono.Basics[Color.B]);
    }

    [Fact]
    public void CountsTheLandsTheDeckPlaysAlreadyTowardItsColors()
    {
        // Refute and Murder want 14 sources each. Twelve open slots split 6/6 by pips; with the player's 12 Swamps in the deck, black has
        // plenty and blue none, so every basic added is an Island.
        List<(Card, int)> spells = [(T["Refute"], 4), (T["Murder"], 4)];
        var even = ManaBaseBuilder.Build(Color.U | Color.B, spells, [], 12, _ => false);
        Assert.Equal((6, 6), (even.Basics[Color.U], even.Basics[Color.B]));
        var added = ManaBaseBuilder.Build(Color.U | Color.B, spells, [], 12, _ => false, inDeck: [(T["Swamp"], 12)]);
        Assert.Equal((12, 0), (added.Basics[Color.U], added.Basics[Color.B]));
    }

    [Fact]
    public void GivesAColorlessDeckWastesAndCountsFetchedBasics()
    {
        Assert.Equal(22, ManaBaseBuilder.Build(Color.None, [], [], 22, _ => false).Basics[Color.None]);
        Assert.Equal(Color.W | Color.U | Color.B | Color.R | Color.G, ManaText.Fetches("{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."));
        Assert.Equal(Color.U | Color.G, ManaText.Fetches("Search your library for a Forest or Island card, put it onto the battlefield, then shuffle."));
        Assert.True(ManaText.EntersTapped("{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."));
        Assert.True(ManaText.EntersTapped("This land enters tapped unless you control two or fewer other lands."));
        Assert.False(ManaText.EntersTapped("{T}: Add {C}."));
    }
}

public class DeckCheckTests
{
    private static readonly TestIndex T = Dimir.Build();

    private static List<DeckCheck> Run(List<(Card, int)> list, Color colors, string? pace = null, int owned = 4, WildcardBudget? budget = null)
        => DeckChecks.Run(list, colors, Format.Standard, _ => owned, budget ?? WildcardBudget.None, _ => [], pace);

    [Fact]
    public void FindsTheRulesADeckBreaks()
    {
        var checks = Run([(T["Opt"], 5), (T["Bolt"], 4), (T["Swamp"], 20)], Color.U | Color.B, owned: 3);
        Assert.Contains(checks, c => c.Kind == CheckKind.Size && c.Value == 29);
        Assert.Contains(checks, c => c.Kind == CheckKind.Copies && c.Card == "Opt");
        Assert.Contains(checks, c => c.Kind == CheckKind.OffColor && c.Card == "Bolt");
        Assert.Contains(checks, c => c.Kind == CheckKind.NotOwned && c.Card == "Opt" && c.Value == 5 && c.Target == 3);
        Assert.DoesNotContain(checks, c => c.Card == "Swamp");
        Assert.Equal("Bolt is outside the deck's colors.", DeckChecks.Describe(checks.First(c => c.Kind == CheckKind.OffColor), Language.En));
        Assert.Equal("Bolt jest poza kolorami talii.", DeckChecks.Describe(checks.First(c => c.Kind == CheckKind.OffColor), Language.Pl));
    }

    [Fact]
    public void BasicLandsTakeAnyNumberOfCopiesAndCountAsLandsAndSources()
    {
        // 30 Swamps the player does not own: no limit, nothing to craft; they are the deck's lands and its black sources.
        List<(Card, int)> list = [(T["Murder"], 4), (T["Nighthawk"], 4), (T["Swamp"], 30)];
        Assert.DoesNotContain(Run(list, Color.B, owned: 0), c => c.Card == "Swamp");
        var stats = DeckChecks.Stats(list, _ => []);
        Assert.Equal((38, 30, 30), (stats.Cards, stats.Lands, stats.Sources[Colors.IndexOf(Color.B)]));
    }

    [Fact]
    public void CopiesBeyondTheOnesOwnedTakeWildcardsOfTheirRarity()
    {
        List<(Card, int)> list = [(T["Bomb"], 4), (T["Swamp"], 56)];
        Assert.DoesNotContain(Run(list, Color.B, owned: 0, budget: new WildcardBudget(0, 0, 4, 0)), c => c.Kind is CheckKind.NotOwned or CheckKind.Budget);
        var over = Run(list, Color.B, owned: 0, budget: new WildcardBudget(0, 0, 3, 0)).Single(c => c.Kind == CheckKind.Budget);
        Assert.Equal((4, 3, Rarity.Rare), (over.Value, over.Target, over.Rarity));
    }

    [Fact]
    public void ComparesTheSourcesOfEachColorWithItsMostDemandingSpell()
    {
        // Murder (BB at mana value 3) wants 14 black sources and Opt (U at 1) 10 blue: 12 Swamps and 4 Islands give neither.
        List<(Card, int)> list = [(T["Murder"], 4), (T["Opt"], 4), (T["Swamp"], 12), (T["Island"], 4)];
        var sources = Run(list, Color.U | Color.B).Where(c => c.Kind == CheckKind.Sources).ToList();
        Assert.Contains(sources, c => c.Card == "Murder" && c.Value == 12 && c.Target == 14);
        Assert.Contains(sources, c => c.Card == "Opt" && c.Value == 4 && c.Target == 10);
    }

    [Fact]
    public void ChecksTheCurveAndTheRolesForThePace()
    {
        List<(Card, int)> list = [(T["Opt"], 4), (T["Murder"], 4), (T["Wurm"], 2), (T["Terror"], 3), (T["Drain"], 4), (T["Dismal Backwater"], 4), (T["Swamp"], 20)];
        var checks = DeckChecks.Run(list, Color.U | Color.B, null, _ => 4, WildcardBudget.None, card => card.Name == "Murder" ? [Roles.Interaction] : [], Paces.Aggro,
            entersTapped: card => card.Name == "Dismal Backwater");
        Assert.Contains(checks, c => c.Kind == CheckKind.NoTwoDrops);
        Assert.Contains(checks, c => c.Kind == CheckKind.EarlyPlays && c.Value == 0 && c.Target == 12);
        Assert.DoesNotContain(checks, c => c.Kind == CheckKind.Interaction);
        Assert.Contains(checks, c => c.Kind == CheckKind.TopHeavy && c.Value == 5 && c.Target == 4);
        Assert.DoesNotContain(checks, c => c.Kind == CheckKind.TappedLands);
        var control = DeckChecks.Run(list, Color.U | Color.B, null, _ => 4, WildcardBudget.None, _ => [], Paces.Control, entersTapped: _ => true);
        Assert.Contains(control, c => c.Kind == CheckKind.Interaction && c.Target == 10);
        Assert.Contains(control, c => c.Kind == CheckKind.TappedLands && c.Value == 24);
    }
}

public class CardPoolTests
{
    private static readonly TestIndex T = Dimir.Build();

    [Fact]
    public void ListsTheDeckFirstThenOwnedCardsInItsColorsAndCraftsOfRaritiesTheBudgetHas()
    {
        var owned = Dimir.Owned(T);
        var pool = CardPool.Build(T.Index, owned, Format.Standard, Color.U | Color.B, [(T["Murder"], 2), (T["Swamp"], 10)], ["Murder"], [T["Bomb"]], budget: new WildcardBudget(0, 0, 1, 0));
        Assert.Equal(["Murder", "Swamp"], pool.Cards.Take(2).Select(c => c.Card.Name));
        Assert.True(pool.Cards[0].Pinned);
        Assert.Equal(2, pool.Cards[0].Spare);
        Assert.DoesNotContain(pool.Cards, c => c.Card.Name == "Bolt");
        Assert.Equal("Bomb", pool.Cards[^1].Card.Name);
        Assert.Equal(Rarity.Rare, pool.Cards[^1].CraftRarity);
        Assert.Null(pool.Of(T["Opt"])!.CraftRarity);
        Assert.Equal(Enumerable.Range(1, pool.Cards.Count).Select(i => "c" + i), pool.Ids);
    }

    [Fact]
    public void KeepsCardsOffMtgArenaOutOfArenaFormats()
    {
        var t = Synthetic.Build(Synthetic.Card("Paper Only", "{B}", "Instant", "Draw a card.", onArena: false), Synthetic.Card("On Arena", "{B}", "Instant", "Draw a card."));
        var owned = Synthetic.Collection(t.Index, ("Paper Only", 4), ("On Arena", 4));
        Assert.Equal(["On Arena"], CardPool.Build(t.Index, owned, Format.Standard, null).Cards.Select(c => c.Card.Name));
        Assert.Equal(2, CardPool.Build(t.Index, owned, Format.Modern, null).Cards.Count);
    }
}

public class DeckListsTests
{
    private static readonly TestIndex T = Dimir.Build();

    [Fact]
    public void AManaBaseOnlyAddsToTheLandsThePlayerSet()
    {
        var lists = new DeckLists(T.Index, T.Texts);
        // The player's 12 Swamps stay as they are; the owned duals and the basics fill the deck to 24 lands, all Islands as black has plenty.
        List<(Card, int)> deck = [(T["Refute"], 4), (T["Murder"], 4), (T["Swamp"], 12)];
        var filled = lists.WithManaBase(deck, Color.U | Color.B, Dimir.Owned(T), Format.Standard, lands: 24);
        Assert.Equal(["4 Refute", "4 Murder", "12 Swamp", "4 Dismal Backwater", "8 Island"], filled.Select(x => $"{x.Copies} {x.Card.Name}"));
        // A deck with its lands already comes back as it is.
        Assert.Equal(deck, lists.WithManaBase(deck, Color.U | Color.B, Dimir.Owned(T), Format.Standard, lands: 12));
    }
}

public class DeckDesignerTests
{
    private static readonly TestIndex T = Dimir.Build();

    [Fact]
    public async Task BuildsTheDeckClaudeDesignsAndRevisesItOnceWhenTheChecksFindProblems()
    {
        var claude = new FakeClaude
        {
            // First a deck with an off-color card, an extra copy and an id that names nothing; then the deck as it should be.
            Answer = (_, input, n) => n == 1
                ? Dimir.Deck(input, 24, ("Bolt", 2)).Replace("\"copies\":4", "\"copies\":5").Replace("\"cards\":[", "\"cards\":[{\"card\":\"c999\",\"copies\":2,\"roles\":[],\"why\":\"\"},")
                : Dimir.Deck(input),
        };
        var designer = new DeckDesigner(T.Index, T.Texts, claude);
        var deck = await designer.BuildAsync(new DeckRequest { Text = "control", Format = Format.Standard }, Dimir.Owned(T), CancellationToken.None);

        Assert.Equal(2, claude.Questions.Count);
        var revision = claude.Questions[1].Input;
        Assert.Contains("Bolt is outside the deck's colors.", revision);
        Assert.Contains("Opt: 5 copies, the limit is 4.", revision);
        Assert.Contains("c999", revision);
        Assert.Contains("Request: control", claude.Questions[0].Input);
        Assert.Contains("Colors: open, choose them", claude.Questions[0].Input);

        Assert.Equal(60, deck.Cards.Sum(x => x.Copies));
        Assert.Equal(Color.U | Color.B, deck.Colors);
        Assert.Equal(24, deck.Stats.Lands);
        Assert.Equal(4, deck.Cards.Single(x => x.Card.Name == "Dismal Backwater").Copies);
        Assert.NotEmpty(deck.FirstChecks);
        Assert.Equal("Dimir Control", deck.Plan.Name);
        Assert.Equal(["Opt", "Stab"], deck.Plan.Engine.Single().Enablers);
        Assert.Contains(deck.Plan.Notes, n => n.Name == "Murder" && n.Roles.Contains(Roles.Interaction));
        Assert.Empty(deck.Fixes);
    }

    [Fact]
    public async Task KeepsToTheRulesWhateverClaudeAnswers()
    {
        // Both answers: 42 nonland copies with 24 lands, Bolt off the colors Claude gave, Wurm at 4 copies (one owned).
        var claude = new FakeClaude { Answer = (_, input, _) => Dimir.Deck(input, 24, ("Bolt", 2), ("Wurm", 4)) };
        var deck = await new DeckDesigner(T.Index, T.Texts, claude).BuildAsync(new DeckRequest { Format = Format.Standard }, Dimir.Owned(T), CancellationToken.None);
        Assert.Equal(2, claude.Questions.Count);
        Assert.Equal(60, deck.Cards.Sum(x => x.Copies));
        Assert.DoesNotContain(deck.Cards, x => x.Card.Name == "Bolt");
        Assert.Equal(1, deck.Cards.Single(x => x.Card.Name == "Wurm").Copies);
        Assert.Contains(deck.Fixes, f => f.StartsWith("Wurm: 4 copies cut to 1"));
        Assert.Contains(deck.Fixes, f => f.StartsWith("One copy of"));
        Assert.Contains(deck.Fixes, f => f.StartsWith("Bolt left out"));
    }

    [Fact]
    public async Task CraftsInASecondPassWithinTheWildcards()
    {
        var claude = new FakeClaude
        {
            Answer = (schema, input, n) => n == 1
                ? Dimir.Deck(input)
                : JsonSerializer.Serialize(new
                {
                    name = "Dimir Control",
                    pace = "control",
                    plan = "Answer everything, then win with Terror or the Demon.",
                    engine = Array.Empty<object>(),
                    lands = 24,
                    changes = new[]
                    {
                        new { add = Dimir.IdOf(input, "Bomb"), copies = 3, remove = new[] { new { card = Dimir.IdOf(input, "Drain"), copies = 3 } }, roles = new[] { "threat" }, why = "A flier that punishes draws." },
                    },
                    notes = Array.Empty<object>(),
                }),
        };
        var deck = await new DeckDesigner(T.Index, T.Texts, claude).BuildAsync(
            new DeckRequest { Format = Format.Standard, Colors = Color.U | Color.B, Budget = new WildcardBudget(0, 0, 2, 0) }, Dimir.Owned(T), CancellationToken.None);
        // Asked in its colors, the pool holds no red card at all.
        Assert.DoesNotContain("· Bolt", claude.Questions[0].Input);
        Assert.Contains("\"changes\"", claude.Questions[1].Schema);
        Assert.Contains("craft rare", claude.Questions[1].Input);
        // Two rare wildcards: two of the three copies asked for come in, in place of two copies of Drain.
        var change = deck.Crafted.Single();
        Assert.Equal((2, 2, Rarity.Rare), (change.Copies, change.Craft, change.CraftRarity));
        Assert.Equal(2, deck.Cards.Single(x => x.Card.Name == "Bomb").Copies);
        Assert.Equal(2, deck.Cards.Single(x => x.Card.Name == "Drain").Copies);
        Assert.Equal(60, deck.Cards.Sum(x => x.Copies));
        Assert.DoesNotContain(deck.Checks, c => c.Kind is CheckKind.Budget or CheckKind.NotOwned);
    }

    [Fact]
    public async Task SuggestsTheNextCardsForADeckSoFarWithinItsFreeSlotsAndThePins()
    {
        var claude = new FakeClaude
        {
            Answer = (_, input, _) => JsonSerializer.Serialize(new
            {
                name = "Dimir",
                pace = "control",
                plan = "Kill creatures, draw cards.",
                engine = Array.Empty<object>(),
                lands = 24,
                changes = new object[]
                {
                    new { add = Dimir.IdOf(input, "Stab"), copies = 4, remove = Array.Empty<object>(), roles = new[] { "interaction" }, why = "Cheap removal." },
                    new { add = Dimir.IdOf(input, "Cave Bat"), copies = 6, remove = Array.Empty<object>(), roles = new[] { "early" }, why = "An early flier." },
                    new { add = "c999", copies = 2, remove = Array.Empty<object>(), roles = Array.Empty<string>(), why = "" },
                    new { add = Dimir.IdOf(input, "Looter"), copies = 4, remove = new[] { new { card = Dimir.IdOf(input, "Murder"), copies = 2 } }, roles = new[] { "card-advantage" }, why = "Card flow." },
                },
                notes = new[] { new { card = Dimir.IdOf(input, "Murder"), roles = new[] { "interaction" }, why = "Kills anything." } },
            }),
        };
        var deck = new DeckSoFar { Cards = [(T["Opt"], 4), (T["Murder"], 4)], Pinned = ["Murder"], MaxCopies = 10 };
        var changes = await new DeckDesigner(T.Index, T.Texts, claude).SuggestAsync(new DeckRequest { Format = Format.Standard }, deck, Dimir.Owned(T), [], CancellationToken.None);

        var input = claude.Questions.Single().Input;
        Assert.Contains("no lands yet", input);
        Assert.Contains("Bring in at most 10 copies in all.", input);
        Assert.Contains("The deck has no plan yet: write one from its cards.", input);
        Assert.Contains("4 in deck, pinned, 4 owned · Murder", input);
        Assert.DoesNotContain("· Bolt", input);
        Assert.EndsWith("\nSuggest the next cards.", input);

        // Stab comes in, Cave Bat only with the copies owned, then the 10-copy limit leaves Looter 2; Murder is pinned and stays.
        Assert.Equal(["4 Stab", "4 Cave Bat", "2 Looter"], changes.Changes.Select(c => $"{c.Copies} {c.Card.Name}"));
        Assert.All(changes.Changes, c => Assert.Empty(c.Out));
        Assert.Contains(changes.Dropped, d => d.Contains("c999"));
        Assert.Contains(changes.Dropped, d => d == "Murder stays: it is pinned.");
        Assert.True(changes.Free > 30);
        Assert.Equal("Kill creatures, draw cards.", changes.Plan.Plan);
        Assert.Contains(changes.Plan.Notes, n => n.Name == "Murder" && n.Why == "Kills anything.");
        Assert.Contains(changes.Plan.Notes, n => n.Name == "Stab" && n.Why == "Cheap removal.");

        var after = DeckLists.Apply(deck.Cards, changes.Changes);
        Assert.Equal(["4 Opt", "4 Murder", "4 Stab", "4 Cave Bat", "2 Looter"], after.Select(x => $"{x.Copies} {x.Card.Name}"));
    }

    [Fact]
    public async Task SwapsInAFullDeckTakeOutWhatTheyBringIn()
    {
        var full = new List<(Card, int)> { (T["Opt"], 4), (T["Murder"], 4), (T["Stab"], 4), (T["Drain"], 4), (T["Looter"], 4), (T["Cave Bat"], 4), (T["Refute"], 4), (T["Nighthawk"], 4), (T["Divination"], 4), (T["Swamp"], 12), (T["Island"], 12) };
        var claude = new FakeClaude
        {
            Answer = (_, input, _) => JsonSerializer.Serialize(new
            {
                name = "Dimir",
                pace = "control",
                plan = "",
                engine = Array.Empty<object>(),
                lands = 24,
                changes = new object[]
                {
                    new { add = Dimir.IdOf(input, "Terror"), copies = 3, remove = Array.Empty<object>(), roles = new[] { "threat" }, why = "No room without a cut." },
                    new { add = Dimir.IdOf(input, "Terror"), copies = 3, remove = new[] { new { card = Dimir.IdOf(input, "Divination"), copies = 3 } }, roles = new[] { "threat" }, why = "A finisher." },
                    new { add = Dimir.IdOf(input, "Dismal Backwater"), copies = 2, remove = new[] { new { card = Dimir.IdOf(input, "Swamp"), copies = 1 }, new { card = Dimir.IdOf(input, "Island"), copies = 1 } }, roles = new[] { "ramp" }, why = "Fixing." },
                },
                notes = Array.Empty<object>(),
            }),
        };
        var changes = await new DeckDesigner(T.Index, T.Texts, claude).SuggestAsync(new DeckRequest(), new DeckSoFar { Cards = full, MaxCopies = 8 }, Dimir.Owned(T), [], CancellationToken.None);
        Assert.Contains("The deck is full: 60 cards.", claude.Questions.Single().Input);
        Assert.Equal(0, changes.Free);
        Assert.Equal(["3 Terror", "2 Dismal Backwater"], changes.Changes.Select(c => $"{c.Copies} {c.Card.Name}"));
        var after = DeckLists.Apply(full, changes.Changes);
        Assert.Equal(60, after.Sum(x => x.Copies));
        // The player's basics change only by the swap that names them.
        Assert.Equal((11, 11), (after.Single(x => x.Card.Name == "Swamp").Copies, after.Single(x => x.Card.Name == "Island").Copies));
        Assert.Contains(changes.Dropped, d => d.StartsWith("Terror cannot come in"));
    }

    [Fact]
    public async Task RevisesTheSuggestionsWithThePlayersCommentsOnEveryRound()
    {
        // The deck after the second round's lands were made.
        var deck = new List<(Card, int)> { (T["Opt"], 4), (T["Murder"], 4), (T["Stab"], 4), (T["Drain"], 4), (T["Looter"], 4), (T["Cave Bat"], 4), (T["Refute"], 4), (T["Nighthawk"], 4), (T["Divination"], 4), (T["Dismal Backwater"], 2), (T["Swamp"], 11), (T["Island"], 11) };
        var claude = new FakeClaude
        {
            Answer = (_, input, _) => JsonSerializer.Serialize(new
            {
                name = "Dimir",
                pace = "control",
                plan = "",
                engine = Array.Empty<object>(),
                lands = 24,
                changes = new object[]
                {
                    new { add = Dimir.IdOf(input, "Terror"), copies = 2, remove = new[] { new { card = Dimir.IdOf(input, "Divination"), copies = 2 } }, roles = new[] { "threat" }, why = "A cheap finisher." },
                },
                notes = Array.Empty<object>(),
            }),
        };
        IReadOnlyList<SuggestRound> rounds =
        [
            new([new ProposedChange("Wurm", 1, [("Opt", 1)], Made: false, Comment: "Too slow.")], "Keep [[Opt]],\nit is my best early play."),
            new([new ProposedChange("Terror", 3, [("Divination", 3)], Made: false, Comment: " Two are enough. "), new ProposedChange("Dismal Backwater", 2, [("Swamp", 1), ("Island", 1)], Made: true)], ""),
        ];
        var changes = await new DeckDesigner(T.Index, T.Texts, claude).SuggestAsync(new DeckRequest(), new DeckSoFar { Cards = deck, MaxCopies = 8 }, Dimir.Owned(T), rounds, CancellationToken.None);

        var input = claude.Questions.Single().Input;
        string Id(string name) => Dimir.IdOf(input, name);
        // Every round comes back, oldest first, its cards by their ids in this question, with the changes made and every comment on one line.
        Assert.Contains("\nYour earlier suggestions for this deck, oldest first, and the player's comments on them:\nRound 1:\n"
            + $"- 1 [[{Id("Wurm")}]] in for 1 [[{Id("Opt")}]]: not made. The player: \"Too slow.\"\n"
            + $"The player on all of them: \"Keep [[{Id("Opt")}]], it is my best early play.\"\n"
            + "Round 2:\n"
            + $"- 3 [[{Id("Terror")}]] in for 3 [[{Id("Divination")}]]: not made. The player: \"Two are enough.\"\n"
            + $"- 2 [[{Id("Dismal Backwater")}]] in for 1 [[{Id("Swamp")}]], 1 [[{Id("Island")}]]: made.\n", input);
        Assert.Contains("Revise your suggestions with the player's comments, for the deck as it is now", input);
        Assert.EndsWith("Return every change to make now: the ones you keep and the new ones.", input);
        Assert.DoesNotContain("Suggest the changes.", input);
        // The revision is checked like any suggestion.
        Assert.Equal(["2 Terror"], changes.Changes.Select(c => $"{c.Copies} {c.Card.Name}"));
        Assert.Equal([("Divination", 2)], changes.Changes.Single().Out.Select(o => (o.Card.Name, o.Copies)));
    }

    [Fact]
    public void RevisingShowsTheNewestOfManyRounds()
    {
        var pool = CardPool.Build(T.Index, Dimir.Owned(T), null, Color.U | Color.B, [(T["Murder"], 4)]);
        var rounds = Enumerable.Range(1, 40).Select(i => new SuggestRound([new ProposedChange("Opt", 4, [], Made: false, Comment: $"Comment {i}: " + new string('x', 1000))], "")).ToList();
        var input = DesignPrompts.ChangesInput(new DeckRequest(), pool, T.Texts, null, 56, 24, false, 10, rounds);
        Assert.Contains("earlier rounds are left out.)", input);
        Assert.Contains("Round 40:", input);
        Assert.Contains("Comment 40: ", input);
        Assert.DoesNotContain("Comment 1: ", input);
        Assert.True(input.Length < DesignPrompts.MaxConversationChars + 6_000);
    }

    [Fact]
    public async Task ProposesDeckIdeasFromTheWholeCollection()
    {
        var claude = new FakeClaude
        {
            Answer = (_, input, _) => JsonSerializer.Serialize(new
            {
                ideas = new[]
                {
                    new { name = "Dimir Terror", colors = "UB", pace = "control", pitch = "Spells fuel Terror.", keyCards = new[] { Dimir.IdOf(input, "Terror"), Dimir.IdOf(input, "Opt"), "c999" }, request = "UB control with Terror" },
                    new { name = "", colors = "B", pace = "aggro", pitch = "", keyCards = Array.Empty<string>(), request = "nameless" },
                },
            }),
        };
        var ideas = await new DeckDesigner(T.Index, T.Texts, claude).IdeasAsync(new DeckRequest { Format = Format.Standard }, Dimir.Owned(T), CancellationToken.None);
        var idea = Assert.Single(ideas);
        Assert.Equal(("Dimir Terror", Color.U | Color.B, "control"), (idea.Name, idea.Colors, idea.Pace));
        Assert.Equal(["Terror", "Opt"], idea.KeyCards);
        Assert.DoesNotContain("Dismal Backwater", claude.Questions.Single().Input);
    }

    [Fact]
    public void ReadsTheCardsOfAReplyAndTheChangesItProposes()
    {
        var pool = CardPool.Build(T.Index, Dimir.Owned(T), Format.Standard, Color.U | Color.B, [(T["Murder"], 4), (T["Opt"], 4)], ["Murder"]);
        string Id(string name) => pool.Of(T[name])!.Id;
        var answer = JsonDocument.Parse($$"""
            {"reply":"[[{{Id("Murder")}}]] and [[opt]] stay; [[Black Lotus]] is not yours, and {{Id("Opt")}} is cheap.",
             "changes":[
               {"add":"{{Id("Terror")}}","copies":2,"remove":[{"card":"{{Id("Opt")}}","copies":2},{"card":"c999","copies":1}],"roles":["threat","nonsense"],
                "why":"[[{{Id("Terror")}}]] ends the game sooner than {{Id("Opt")}}."},
               {"add":"c999","copies":1,"remove":[],"roles":[],"why":""}]}
            """).RootElement;

        var chat = DesignPrompts.ReadChat(answer, pool);
        // Cards of the question become [[Name]] for the app to show, whether by id, by name in any case or by a bare id; others lose the brackets.
        Assert.Equal("[[Murder]] and [[Opt]] stay; Black Lotus is not yours, and [[Opt]] is cheap.", chat.Text);
        Assert.Equal(2, chat.Changes.Count);
        var terror = chat.Changes[0];
        Assert.Equal(("Terror", 2), (terror.In!.Card.Name, terror.Copies));
        Assert.Equal([("Opt", 2)], terror.Out.Select(o => (o.Card.Card.Name, o.Copies)));
        Assert.Equal(["threat"], terror.Roles);
        Assert.Equal("Terror ends the game sooner than Opt.", terror.Why);
        // An id that names no card stays, for the checks to say why it was not taken.
        Assert.Equal((null, "c999"), (chat.Changes[1].In, chat.Changes[1].InId));
    }

    [Fact]
    public async Task RepliesWithTheConversationAndChecksTheChangesItProposes()
    {
        var full = new List<(Card, int)> { (T["Opt"], 4), (T["Murder"], 4), (T["Stab"], 4), (T["Drain"], 4), (T["Looter"], 4), (T["Cave Bat"], 4), (T["Refute"], 4), (T["Nighthawk"], 4), (T["Divination"], 4), (T["Swamp"], 12), (T["Island"], 12) };
        var claude = new FakeClaude
        {
            Answer = (_, input, _) => JsonSerializer.Serialize(new
            {
                reply = $"Done: [[{Dimir.IdOf(input, "Terror")}]] comes in for [[{Dimir.IdOf(input, "Divination")}]].",
                changes = new object[]
                {
                    new { add = Dimir.IdOf(input, "Terror"), copies = 2, remove = new[] { new { card = Dimir.IdOf(input, "Divination"), copies = 2 } }, roles = new[] { "threat" }, why = "A cheap finisher." },
                    new { add = Dimir.IdOf(input, "Wurm"), copies = 1, remove = new[] { new { card = Dimir.IdOf(input, "Opt"), copies = 1 } }, roles = new[] { "threat" }, why = "A sweeper." },
                    new { add = Dimir.IdOf(input, "Dismal Backwater"), copies = 4, remove = Array.Empty<object>(), roles = new[] { "ramp" }, why = "Fixing." },
                },
            }),
        };
        var deck = new DeckSoFar { Cards = full, Pinned = ["Opt"] };
        IReadOnlyList<ChatTurn> conversation =
        [
            new(true, "Why is [[Murder]] here?", []),
            new(false, "[[Murder]] kills anything. [[Terror]] could replace [[Divination]].", [new ProposedChange("Terror", 1, [("Divination", 1)], Made: false)]),
        ];
        var reply = await new DeckDesigner(T.Index, T.Texts, claude).ChatAsync(new DeckRequest { Format = Format.Standard }, deck, Dimir.Owned(T), conversation,
            "Swap two Divinations for Terror.", CancellationToken.None);

        var (system, schema, input) = claude.Questions.Single();
        Assert.Contains("Nothing you say changes the deck.", system);
        Assert.Contains("\"reply\"", schema);
        Assert.Contains("The deck is full: 60 cards.", input);
        Assert.Contains("4 in deck, pinned, 4 owned · Opt", input);
        // The player's other cards may join the deck: owned, in its colors; no card to craft.
        Assert.Contains("· Terror {6}{U}", input);
        Assert.DoesNotContain("· Bolt", input);
        Assert.DoesNotContain("· Bomb", input);
        // The conversation names cards by their ids in this question, with the changes proposed and whether the player made them.
        Assert.Contains($"Player: Why is [[{Dimir.IdOf(input, "Murder")}]] here?", input);
        Assert.Contains($"Changes you proposed: 1 [[{Dimir.IdOf(input, "Terror")}]] in for 1 [[{Dimir.IdOf(input, "Divination")}]], not made.", input);
        Assert.EndsWith("The player's new message, to reply to:\nSwap two Divinations for Terror.\n", input);

        Assert.Equal("Done: [[Terror]] comes in for [[Divination]].", reply.Text);
        // Terror for Divination as asked; Opt is pinned and stays, so Wurm has nothing to replace in a full deck; the lands bring nothing out.
        var change = Assert.Single(reply.Changes);
        Assert.Equal(("Terror", 2, 0), (change.Card.Name, change.Copies, change.Craft));
        Assert.Equal([("Divination", 2)], change.Out.Select(o => (o.Card.Name, o.Copies)));
        Assert.Equal(0, reply.Free);
        Assert.Contains("Opt stays: it is pinned.", reply.Dropped);
        Assert.Contains(reply.Dropped, d => d.StartsWith("Wurm cannot come in"));
        Assert.Contains(reply.Dropped, d => d.StartsWith("Dismal Backwater cannot come in"));
    }

    [Fact]
    public void AskingShowsTheNewestOfALongConversation()
    {
        var pool = CardPool.Build(T.Index, Dimir.Owned(T), null, Color.U | Color.B, [(T["Murder"], 4)]);
        var conversation = Enumerable.Range(1, 40).Select(i => new ChatTurn(i % 2 == 1, $"Message {i}: " + new string('x', 1000), [])).ToList();
        var input = DesignPrompts.ChatInput(new DeckRequest(), pool, T.Texts, null, 56, 24, false, conversation, "And now?");
        Assert.Contains("The deck has no plan written for it.", input);
        Assert.Contains("earlier messages are left out.", input);
        Assert.Contains("Message 40: ", input);
        Assert.DoesNotContain("Message 1: ", input);
        Assert.True(input.Length < DesignPrompts.MaxConversationChars + 4_000);
    }

    [Fact]
    public void NamedCardsPassTheChecksOnNamedCards()
    {
        Assert.Equal("Bomb", NamedCards.Check(T.Index, "bomb", Format.Standard, Color.B, new WildcardBudget(0, 0, 1, 0)).Card?.Name);
        Assert.Null(NamedCards.Check(T.Index, "Bomb", Format.Standard, Color.B, new WildcardBudget(4, 4, 0, 4)).Card);
        Assert.Equal("outside the deck's colors (R)", NamedCards.Check(T.Index, "Bolt", Format.Standard, Color.U | Color.B, new WildcardBudget(4, 0, 0, 0)).Why);
        Assert.Equal("no card has this name", NamedCards.Check(T.Index, "Black Lotus", null, Color.None, new WildcardBudget(4, 4, 4, 4)).Why);
        Assert.Equal("a basic land", NamedCards.Check(T.Index, "Swamp", null, Color.None, new WildcardBudget(4, 4, 4, 4)).Why);
    }

    [Fact]
    public void TheValidatorRefusesADeckThatBreaksTheRules()
    {
        List<(Card, int)> deck = [(T["Opt"], 4), (T["Swamp"], 56)];
        DeckValidator.Validate(deck, Color.U, Format.Standard, _ => 4);
        Assert.Throws<InvalidOperationException>(() => DeckValidator.Validate([(T["Opt"], 4), (T["Swamp"], 55)], Color.U, Format.Standard, _ => 4));
        Assert.Throws<InvalidOperationException>(() => DeckValidator.Validate(deck, Color.B, Format.Standard, _ => 4));
        Assert.Throws<InvalidOperationException>(() => DeckValidator.Validate(deck, Color.U, Format.Standard, _ => 3));
    }
}
