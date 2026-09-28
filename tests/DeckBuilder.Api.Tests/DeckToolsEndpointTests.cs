using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DeckBuilder.Api.Ai;
using DeckBuilder.Contracts;
using DeckBuilder.DataBuild.Config;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckBuilder.Api.Tests;

/// <summary>Answers like Claude would, from a function of the question; counts the calls.</summary>
public sealed class FakeClaude : IClaude
{
    private int _calls;

    public bool Available { get; set; } = true;

    public string Model => "fake/low";

    public int Calls => _calls;

    public Func<string, string, JsonElement> Answer { get; set; } = (_, _) => JsonDocument.Parse("{}").RootElement;

    public Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(Answer(schema, input));
    }
}

/// <summary>The fixture index with theme thresholds small enough for its dozen cards, and a fake Claude.</summary>
public sealed class ThemedApiFactory : IndexedApiFactory
{
    public FakeClaude Claude { get; } = new();

    protected override ThemeSettings? Themes => new()
    {
        MinMembers = 1,
        MinPayoffs = 1,
        DeckMembers = 1,
        DeckPayoffs = 1,
        MemberQuota = 4,
        TribeQuota = 4,
        PayoffQuota = 2,
        MinTaggerCards = 1,
    };

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<IClaude>();
        services.AddSingleton<IClaude>(Claude);
    }
}

public class DeckToolsEndpointTests : IClassFixture<ThemedApiFactory>
{
    private const string Unit = "sacrifice-B";
    private readonly ThemedApiFactory _factory;

    public DeckToolsEndpointTests(ThemedApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>Four Viscera Seer, four Doom Blade and basics: a sacrifice outlet with nothing that rewards it.</summary>
    private static List<DeckCardDto> List() => [new("Viscera Seer", 4), new("Doom Blade", 4), new("Plains", 52)];

    private HttpClient Client(bool signedIn = false)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        if (signedIn) client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        return client;
    }

    private static async Task<TResponse> PostAsync<TRequest, TResponse>(HttpClient client, string path, TRequest body, JsonTypeInfo<TRequest> request, JsonTypeInfo<TResponse> response)
    {
        using var message = await client.PostAsync(path, JsonContent.Create(body, request));
        Assert.True(message.IsSuccessStatusCode, $"{path}: {(int)message.StatusCode} {await message.Content.ReadAsStringAsync()}");
        return (await message.Content.ReadFromJsonAsync(response))!;
    }

    private static async Task<AiJobDto> WaitAsync(HttpClient client, string jobId)
    {
        for (var i = 0; i < 100; i++)
        {
            var job = (await client.GetFromJsonAsync($"/api/ai/jobs/{jobId}", ContractsJsonContext.Default.AiJobDto))!;
            if (job.Status != "running") return job;
            await Task.Delay(50);
        }
        throw new TimeoutException("the job did not finish");
    }

    [Fact]
    public async Task EvaluatesAnyListAndMarksCardsNotOwned()
    {
        using var client = Client();
        var deck = await PostAsync(client, "/api/decks/evaluate", new EvaluateRequest("4 Viscera Seer", null, null, "en", Unit, [.. List(), new("Blood Artist", 2)]),
            ContractsJsonContext.Default.EvaluateRequest, ContractsJsonContext.Default.DeckDto);
        Assert.Equal(62, deck.TotalCards);
        Assert.Contains(deck.Warnings, w => w.Kind == "wrongsize");
        var entries = deck.Creatures.Concat(deck.Spells).ToList();
        Assert.Equal(4, entries.Single(e => e.Name == "Viscera Seer").Owned);
        var artist = entries.Single(e => e.Name == "Blood Artist");
        Assert.Equal(0, artist.Owned);
        Assert.Equal("uncommon", artist.Rarity);

        using var unknown = await client.PostAsync("/api/decks/evaluate", JsonContent.Create(new EvaluateRequest(null, null, null, "en", Unit, [new("No Such Card", 4)]), ContractsJsonContext.Default.EvaluateRequest));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        using var nounit = await client.PostAsync("/api/decks/evaluate", JsonContent.Create(new EvaluateRequest(null, null, null, "en", "nope-B", List()), ContractsJsonContext.Default.EvaluateRequest));
        Assert.Equal(HttpStatusCode.NotFound, nounit.StatusCode);
    }

    [Fact]
    public async Task ClaudeWritesTheGuideOnceWithCardsFromTheDeckOnly()
    {
        _factory.Claude.Answer = (_, input) =>
        {
            Assert.Contains("c1 · 4× Viscera Seer", input);
            Assert.Contains("Sacrifice a creature: Scry 1.", input);
            return JsonDocument.Parse("""
                {"plan":"Sacrifice creatures to [[c1]] for value.","pace":"midrange",
                 "keyCards":[{"card":"c1","text":"Keep [[c1]] alive."},{"card":"c99","text":"Not a card of the deck."}],
                 "synergies":[{"cards":["c1","c2"],"text":"Seer then Blade."}],
                 "keep":["Two lands and [[c1]]"],"mulligan":["No lands"],
                 "turns":[{"when":"Turns 1-2","text":"Play [[c1]]."}],
                 "tips":["[[Black Lotus]] is not in the deck."],"watchOut":["Graveyard hate"]}
                """).RootElement;
        };
        using var client = Client();
        var request = new GuideRequest(null, "en", Unit, List());
        var status = await client.GetFromJsonAsync("/api/status", ContractsJsonContext.Default.StatusDto);
        Assert.True(status!.Ai);

        var cached = await PostAsync(client, "/api/decks/guide", request with { CachedOnly = true }, ContractsJsonContext.Default.GuideRequest, ContractsJsonContext.Default.GuideResponse);
        Assert.Equal("none", cached.Status);

        var calls = _factory.Claude.Calls;
        var started = await PostAsync(client, "/api/decks/guide", request, ContractsJsonContext.Default.GuideRequest, ContractsJsonContext.Default.GuideResponse);
        Assert.Equal("running", started.Status);
        var job = await WaitAsync(client, started.JobId!);
        Assert.Equal("done", job.Status);
        var guide = job.Guide!;
        Assert.Equal("Sacrifice creatures to [[Viscera Seer]] for value.", guide.Plan);
        Assert.Equal(["Viscera Seer"], guide.KeyCards.Select(k => k.Card));
        Assert.Equal(["Viscera Seer", "Doom Blade"], guide.Synergies.Single().Cards);
        Assert.Equal("Black Lotus is not in the deck.", guide.Tips.Single());

        // Asked again, in another card order: the stored guide, no second call.
        var again = await PostAsync(client, "/api/decks/guide", request with { Cards = [.. List().AsEnumerable().Reverse()] }, ContractsJsonContext.Default.GuideRequest, ContractsJsonContext.Default.GuideResponse);
        Assert.Equal("ready", again.Status);
        Assert.Equal(guide.Plan, again.Guide!.Plan);
        Assert.Equal(calls + 1, _factory.Claude.Calls);
    }

    [Fact]
    public async Task WithoutClaudeTheGuideIsUnavailable()
    {
        using var factory = new ThemedApiFactory();
        await ((Xunit.IAsyncLifetime)factory).InitializeAsync();
        factory.Claude.Available = false;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        var response = await PostAsync(client, "/api/decks/guide", new GuideRequest(null, "pl", Unit, List()), ContractsJsonContext.Default.GuideRequest, ContractsJsonContext.Default.GuideResponse);
        Assert.Equal("unavailable", response.Status);
        await ((Xunit.IAsyncLifetime)factory).DisposeAsync();
    }

    [Fact]
    public async Task ImproveListsOwnedAdditionsAndClaudeReviewsThem()
    {
        _factory.Claude.Answer = (schema, input) =>
        {
            Assert.Contains("Blood Artist", input);
            var first = JsonDocument.Parse(schema).RootElement.GetProperty("properties").GetProperty("picks").GetProperty("items")
                .GetProperty("properties").GetProperty("addition").GetProperty("enum")[0].GetString();
            return JsonDocument.Parse($$"""{"summary":"Add payoffs for [[c1]].","picks":[{"addition":"{{first}}","why":"Drains on every sacrifice."}],"keep":[],"flags":[]}""").RootElement;
        };
        using var client = Client();
        var request = new ImproveRequest("4 Viscera Seer\n4 Doom Blade\n4 Blood Artist", null, null, "en", Unit, List(), new WildcardsDto(0, 0, 0, 0), 8);
        var response = await PostAsync(client, "/api/decks/improve", request, ContractsJsonContext.Default.ImproveRequest, ContractsJsonContext.Default.ImproveResponse);

        var artist = Assert.Single(response.Additions, a => a.Card.Name == "Blood Artist");
        Assert.Equal((4, 4, 0), (artist.Copies, artist.Owned, artist.Craft));
        Assert.True(artist.SynergyGain > 0);
        Assert.Equal([new DeckCardDto("Doom Blade", 4)], artist.Cuts);
        Assert.Contains(response.Plan, a => a.Id == artist.Id);
        Assert.Equal("running", response.ReviewStatus);

        var job = await WaitAsync(client, response.JobId!);
        Assert.Equal("done", job.Status);
        var review = job.Review!;
        Assert.Equal("Add payoffs for [[Viscera Seer]].", review.Summary);
        Assert.Equal("Drains on every sacrifice.", review.Picks.Single().Why);
        Assert.Equal(artist.Id, review.Picks.Single().Addition.Id);

        // The same question again: Claude's review from the database.
        var again = await PostAsync(client, "/api/decks/improve", request, ContractsJsonContext.Default.ImproveRequest, ContractsJsonContext.Default.ImproveResponse);
        Assert.Equal("ready", again.ReviewStatus);
        Assert.Equal(review.Summary, again.Review!.Summary);

        using var badBudget = await client.PostAsync("/api/decks/improve", JsonContent.Create(request with { Budget = new WildcardsDto(-1, 0, 0, 0) }, ContractsJsonContext.Default.ImproveRequest));
        Assert.Equal(HttpStatusCode.BadRequest, badBudget.StatusCode);
    }

    [Fact]
    public async Task ResolveCutsWhatTheAdditionsReplaceAndSparesKeptCards()
    {
        using var client = Client();
        // The fixture has no Arena printing of Blood Artist: only owned copies can come in.
        var request = new ResolveDeckRequest("4 Viscera Seer\n4 Doom Blade\n3 Blood Artist", null, null, "en", Unit, List(), [new("Blood Artist", 4)]);
        var resolved = await PostAsync(client, "/api/decks/resolve", request, ContractsJsonContext.Default.ResolveDeckRequest, ContractsJsonContext.Default.ResolveDeckResponse);
        Assert.Equal([new DeckCardDto("Doom Blade", 3)], resolved.Cuts);
        Assert.Equal(60, resolved.Stats.TotalCards);
        Assert.True(resolved.Stats.Synergy > 0);
        Assert.Equal(new WildcardsDto(0, 0, 0, 0), resolved.Crafts);
        Assert.Equal([new DeckCardDto("Viscera Seer", 4), new DeckCardDto("Doom Blade", 1), new DeckCardDto("Blood Artist", 3), new DeckCardDto("Plains", 52)], resolved.Cards);

        var kept = await PostAsync(client, "/api/decks/resolve", request with { Keep = ["Doom Blade"] }, ContractsJsonContext.Default.ResolveDeckRequest, ContractsJsonContext.Default.ResolveDeckResponse);
        Assert.Equal([new DeckCardDto("Viscera Seer", 3)], kept.Cuts);
    }

    [Fact]
    public async Task SwapsSayWhatEachSuggestionReplacesMadeOnItsOwn()
    {
        using var client = Client();
        // Three Blood Artists owned and no wildcards: three copies can come in; Wrath of God is not owned, so it cannot.
        var request = new SwapsRequest("4 Viscera Seer\n4 Doom Blade\n3 Blood Artist", null, null, "en", Unit, List(),
            [new("s1", "Blood Artist", 4), new("s2", "Wrath of God", 2)], new WildcardsDto(0, 0, 0, 0));
        var swaps = await PostAsync(client, "/api/decks/swaps", request, ContractsJsonContext.Default.SwapsRequest, ContractsJsonContext.Default.SwapsResponse);
        var artist = Assert.Single(swaps.Additions);
        Assert.Equal(("s1", "Blood Artist", 3, 0), (artist.Id, artist.Card.Name, artist.Copies, artist.Craft));
        // What the line says it replaces is what making that change cuts.
        var made = await PostAsync(client, "/api/decks/resolve", new ResolveDeckRequest(request.Text, null, null, "en", Unit, List(), [new("Blood Artist", 3)]),
            ContractsJsonContext.Default.ResolveDeckRequest, ContractsJsonContext.Default.ResolveDeckResponse);
        Assert.Equal(made.Cuts, artist.Cuts);
        Assert.Equal([new DeckCardDto("Doom Blade", 3)], artist.Cuts);

        var kept = await PostAsync(client, "/api/decks/swaps", request with { Keep = ["Doom Blade"] }, ContractsJsonContext.Default.SwapsRequest, ContractsJsonContext.Default.SwapsResponse);
        Assert.Equal([new DeckCardDto("Viscera Seer", 3)], kept.Additions.Single().Cuts);

        using var none = await client.PostAsync("/api/decks/swaps", JsonContent.Create(request with { Additions = [] }, ContractsJsonContext.Default.SwapsRequest));
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task SignedInUsersKeepChangedDecks()
    {
        await _factory.EnsureTestUserAsync();
        using (var anonymous = Client())
        {
            using var denied = await anonymous.GetAsync("/api/saved-decks");
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }

        using var client = Client(signedIn: true);
        using (var put = await client.PutAsync($"/api/saved-decks/{Unit}?lang=en", JsonContent.Create(new SaveDeckRequest("standard", List()), ContractsJsonContext.Default.SaveDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var saved = (await put.Content.ReadFromJsonAsync(ContractsJsonContext.Default.SavedDeckDto))!;
            Assert.Equal(Unit, saved.UnitId);
            Assert.Equal("B", saved.Colors);
            Assert.Equal("standard", saved.Format);
        }
        using (var again = await client.PutAsync($"/api/saved-decks/{Unit}", JsonContent.Create(new SaveDeckRequest(null, [new("Viscera Seer", 4), new("Plains", 56)]), ContractsJsonContext.Default.SaveDeckRequest)))
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var list = await client.GetFromJsonAsync("/api/saved-decks?lang=en", ContractsJsonContext.Default.IReadOnlyListSavedDeckDto);
        var deck = Assert.Single(list!);
        Assert.Equal([new DeckCardDto("Viscera Seer", 4), new DeckCardDto("Plains", 56)], deck.Cards);
        Assert.Null(deck.Format);

        using (var unknown = await client.PutAsync("/api/saved-decks/nope-B", JsonContent.Create(new SaveDeckRequest(null, List()), ContractsJsonContext.Default.SaveDeckRequest)))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using (var delete = await client.DeleteAsync($"/api/saved-decks/{Unit}"))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync("/api/saved-decks", ContractsJsonContext.Default.IReadOnlyListSavedDeckDto))!);
    }
}

public class CustomDeckEndpointTests : IClassFixture<ThemedApiFactory>
{
    private readonly ThemedApiFactory _factory;

    public CustomDeckEndpointTests(ThemedApiFactory factory)
    {
        _factory = factory;
    }

    private HttpClient Client(bool signedIn = true)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        if (signedIn) client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        return client;
    }

    [Fact]
    public async Task SignedInUsersBuildDecksFromNothing()
    {
        await _factory.EnsureTestUserAsync();
        using (var anonymous = Client(signedIn: false))
        using (var denied = await anonymous.GetAsync("/api/custom-decks"))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var client = Client();
        CustomDeckDto created;
        using (var post = await client.PostAsync("/api/custom-decks", JsonContent.Create(new SaveCustomDeckRequest("Deck 1", "", [], []), ContractsJsonContext.Default.SaveCustomDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;
            Assert.Empty(created.Cards);
        }

        // Card names are made canonical; pins keep only cards of the deck; colors are W U B R G.
        using (var put = await client.PutAsync($"/api/custom-decks/{created.Id}", JsonContent.Create(
                   new SaveCustomDeckRequest("Vampires", "u", [new("blood artist", 4)], ["Blood Artist", "Doom Blade"]), ContractsJsonContext.Default.SaveCustomDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var saved = (await put.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;
            Assert.Equal(("Vampires", "U"), (saved.Name, saved.Colors));
            Assert.Equal([new DeckCardDto("Blood Artist", 4)], saved.Cards);
            Assert.Equal(["Blood Artist"], saved.Pinned);
        }
        using (var bad = await client.PutAsync($"/api/custom-decks/{created.Id}", JsonContent.Create(new SaveCustomDeckRequest("", null, null, null), ContractsJsonContext.Default.SaveCustomDeckRequest)))
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var list = await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto);
        Assert.Contains(list!, d => d.Id == created.Id && d.Name == "Vampires");

        using (var delete = await client.DeleteAsync($"/api/custom-decks/{created.Id}"))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto))!, d => d.Id == created.Id);
    }

    [Fact]
    public async Task ImportsAPastedDeckList()
    {
        await _factory.EnsureTestUserAsync();
        const string list = "About\nName Bolt Control\n\nDeck\n4 A-Lightning Bolt\n2 Doom Blade (M12) 92\n2 doom blade (M12) 92\n1 No Such Card (FDN) 1\n7 Plains (M21) 262\n\nSideboard\n2 Viscera Seer (M11) 118\n";
        var request = () => JsonContent.Create(new ImportDeckRequest(list, "Deck 2"), ContractsJsonContext.Default.ImportDeckRequest);

        using (var anonymous = Client(signedIn: false))
        using (var denied = await anonymous.PostAsync("/api/custom-decks/import", request()))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var client = Client();
        using (var post = await client.PostAsync("/api/custom-decks/import", request()))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            var result = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportDeckResponse))!;
            // The list names itself; Arena's rebalanced "A-" card is the paper card; one card on two lines is one entry; basics stay.
            Assert.Equal("Bolt Control", result.Deck.Name);
            Assert.Equal([new DeckCardDto("Lightning Bolt", 4), new DeckCardDto("Doom Blade", 4), new DeckCardDto("Plains", 7)], result.Deck.Cards);
            // Nothing is pinned, so suggestions may still cut cards of an imported deck.
            Assert.Empty(result.Deck.Pinned);
            Assert.Equal([new DeckCardDto("Viscera Seer", 2)], result.Sideboard);
            Assert.Equal([("No Such Card", 1)], result.Unmatched.Select(u => (u.Name, u.Quantity)));
            Assert.Contains((await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto))!, d => d.Id == result.Deck.Id);
        }

        using (var empty = await client.PostAsync("/api/custom-decks/import", JsonContent.Create(new ImportDeckRequest("", "Deck 3"), ContractsJsonContext.Default.ImportDeckRequest)))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        using (var unknown = await client.PostAsync("/api/custom-decks/import", JsonContent.Create(new ImportDeckRequest("Deck\n4 Qqq Zzz Wwww\n", "Deck 3"), ContractsJsonContext.Default.ImportDeckRequest)))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }

    [Fact]
    public async Task EditingADeckAsTextReplacesItsCards()
    {
        await _factory.EnsureTestUserAsync();
        using var client = Client();
        CustomDeckDto deck;
        using (var post = await client.PostAsync("/api/custom-decks", JsonContent.Create(
                   new SaveCustomDeckRequest("Mono black", "b", [new("Blood Artist", 4), new("Viscera Seer", 2)], ["Blood Artist", "Viscera Seer"], "modern"),
                   ContractsJsonContext.Default.SaveCustomDeckRequest)))
            deck = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;

        using (var saved = await client.PostAsync("/api/custom-decks/import", JsonContent.Create(
                   new ImportDeckRequest("Deck\n3 Blood Artist\n4 Doom Blade\n", "ignored", deck.Id), ContractsJsonContext.Default.ImportDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var result = (await saved.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportDeckResponse))!;
            // The text is the deck's cards now; its name, colors, format and the pins still in it are kept.
            Assert.Equal((deck.Id, "Mono black", "B", "modern"), (result.Deck.Id, result.Deck.Name, result.Deck.Colors, result.Deck.Format));
            Assert.Equal([new DeckCardDto("Blood Artist", 3), new DeckCardDto("Doom Blade", 4)], result.Deck.Cards);
            Assert.Equal(["Blood Artist"], result.Deck.Pinned);
        }

        using (var missing = await client.PostAsync("/api/custom-decks/import", JsonContent.Create(
                   new ImportDeckRequest("Deck\n4 Doom Blade\n", null, Guid.NewGuid()), ContractsJsonContext.Default.ImportDeckRequest)))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task CompletingADeckAddsLandsInItsColors()
    {
        using var client = Client(signedIn: false);
        using var response = await client.PostAsync("/api/decks/complete", JsonContent.Create(
            new CompleteDeckRequest(null, null, null, "en", "B", [new("Wrath of God", 2)]), ContractsJsonContext.Default.CompleteDeckRequest));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var deck = (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.DeckDto))!;
        // Black picked, white from Wrath of God, whose pips ask for Plains (the fixture's only basic).
        Assert.Equal("custom-WB", deck.Id);
        Assert.Equal("WB", deck.Colors);
        Assert.Contains(deck.Basics, b => b.Name == "Plains" && b.Count > 0);
        Assert.Equal(2, deck.Creatures.Concat(deck.Spells).Sum(e => e.Copies));
    }

    [Fact]
    public async Task ClaudeNamesCardsTheCardDataThenChecks()
    {
        _factory.Claude.Answer = (schema, input) =>
        {
            Assert.Contains("The player's chosen cards: Blood Artist", input);
            Assert.Contains("Spells the player owns in these colors", input);
            return JsonDocument.Parse("""
                {"summary":"Sacrifice deck around [[c1]].","picks":[],"keep":[],"flags":[],
                 "named":[{"name":"doom blade","copies":3,"why":"Removal the deck needs."},
                          {"name":"Viscera Seer","copies":2,"why":"Fodder."},
                          {"name":"Lightning Bolt","copies":4,"why":"Red, not in the deck's colors."},
                          {"name":"No Such Card","copies":4,"why":"Made up."}]}
                """).RootElement;
        };
        using var client = Client(signedIn: false);
        var request = new ImproveRequest("4 Blood Artist\n4 Viscera Seer\n4 Doom Blade", null, null, "en", "custom-B", [new("Blood Artist", 4)],
            new WildcardsDto(0, 0, 0, 0), 3, Keep: ["Blood Artist"]);
        using var message = await client.PostAsync("/api/decks/improve", JsonContent.Create(request, ContractsJsonContext.Default.ImproveRequest));
        Assert.Equal(HttpStatusCode.OK, message.StatusCode);
        var response = (await message.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImproveResponse))!;
        // Room in the deck: the engine's additions cut nothing.
        var seer = Assert.Single(response.Additions, a => a.Card.Name == "Viscera Seer");
        Assert.Empty(seer.Cuts);
        Assert.Equal("running", response.ReviewStatus);

        AiJobDto job;
        do
        {
            await Task.Delay(50);
            job = (await client.GetFromJsonAsync($"/api/ai/jobs/{response.JobId}", ContractsJsonContext.Default.AiJobDto))!;
        }
        while (job.Status == "running");
        Assert.Equal("done", job.Status);
        var review = job.Review!;
        var blade = Assert.Single(review.Picks);
        Assert.Equal(("Doom Blade", 3, "n1"), (blade.Addition.Card.Name, blade.Addition.Copies, blade.Addition.Id));
        Assert.Equal("Removal the deck needs.", blade.Why);
        Assert.Equal(["Lightning Bolt", "No Such Card"], review.Dropped!.Order());
        // Three cards to add: the Seer did not fit after the Blade, so it stays on offer (under its id on the engine's list) as it could come in alone.
        var seerOffer = Assert.Single(review.Others!);
        Assert.Equal(("Viscera Seer", 2, seer.Id, "Fodder."), (seerOffer.Addition.Card.Name, seerOffer.Addition.Copies, seerOffer.Addition.Id, seerOffer.Why));
    }
}
