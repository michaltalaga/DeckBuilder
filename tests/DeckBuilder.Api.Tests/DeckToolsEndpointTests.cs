using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using DeckBuilder.Api.Data;
using DeckBuilder.Api.Engine;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Llm;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckBuilder.Api.Tests;

/// <summary>Answers like Claude would, from a function of the question; counts the calls.</summary>
public sealed class FakeClaude : ILanguageModel
{
    private int _calls;

    public bool Available { get; set; } = true;

    public string? Unavailable => Available ? null : "off";

    public string Name => "fake/low";

    public int Calls => _calls;

    public Func<string, string, JsonElement> Answer { get; set; } = (_, _) => JsonDocument.Parse("{}").RootElement;

    public Task<JsonElement> AskAsync(string system, string schema, string input, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(Answer(schema, input));
    }

    /// <summary>The id a question gave a card: its line reads "c12 · … · Name …".</summary>
    public static string IdOf(string input, string name)
    {
        var m = Regex.Match(input, @"^(c\d+) · [^\n]*?· " + Regex.Escape(name) + @"( \{| ·|\n)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : throw new InvalidOperationException($"{name} is not in the question");
    }
}

/// <summary>The fixture index and a fake Claude.</summary>
public sealed class ClaudeApiFactory : IndexedApiFactory
{
    public FakeClaude Claude { get; } = new();

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<ILanguageModel>();
        services.AddSingleton<ILanguageModel>(Claude);
    }
}

public class DeckToolsEndpointTests : IClassFixture<ClaudeApiFactory>
{
    private readonly ClaudeApiFactory _factory;

    public DeckToolsEndpointTests(ClaudeApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>Four Viscera Seer, four Doom Blade and basics.</summary>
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
        for (var i = 0; i < 200; i++)
        {
            var job = (await client.GetFromJsonAsync($"/api/ai/jobs/{jobId}", ContractsJsonContext.Default.AiJobDto))!;
            if (job.Status != "running") return job;
            await Task.Delay(50);
        }
        throw new TimeoutException("the job did not finish");
    }

    [Fact]
    public async Task BuildAsksClaudeForADeckOfTheCollectionsCardsKeepsTheRulesAndStoresTheAnswer()
    {
        _factory.Claude.Answer = (schema, input) =>
        {
            if (!schema.Contains("\"lands\"") || schema.Contains("\"changes\"")) throw new InvalidOperationException("not a build question");
            Assert.Contains("Request: board wipes", input);
            Assert.Contains("Wrath of God", input);
            return JsonDocument.Parse($$"""
                {"name":"White Wrath","colors":"W","pace":"control","plan":"Wipe the board with {{FakeClaude.IdOf(input, "Wrath of God")}}.",
                 "engine":[],"lands":24,
                 "cards":[{"card":"{{FakeClaude.IdOf(input, "Wrath of God")}}","copies":4,"roles":["interaction"],"why":"Clears the board."}]}
                """).RootElement;
        };
        using var client = Client();
        var request = new BuildDeckRequest("4 Wrath of God", null, "board wipes", null, null, null, "en");
        var calls = _factory.Claude.Calls;
        var started = await PostAsync(client, "/api/decks/build", request, ContractsJsonContext.Default.BuildDeckRequest, ContractsJsonContext.Default.DesignResponse);
        Assert.Equal("running", started.Status);
        var job = await WaitAsync(client, started.JobId!);
        Assert.True(job.Status == "done", job.Error);
        var design = job.Design!;
        Assert.Equal(("White Wrath", "W", "control"), (design.Name, design.Colors, design.Plan.Pace));
        Assert.Equal("Wipe the board with Wrath of God.", design.Plan.Plan);
        // Four spells and 24 lands: the app fills the deck to 60 with lands, and says so. The 28 cards sent Claude's deck back once.
        Assert.Equal([new DeckCardDto("Wrath of God", 4), new DeckCardDto("Plains", 56)], design.Cards);
        Assert.True(design.Revised);
        Assert.Contains(design.Fixes, f => f.StartsWith("32 more lands"));
        Assert.Equal(calls + 2, _factory.Claude.Calls);
        Assert.Equal(["interaction"], design.Plan.Notes.Single().Roles);

        // The same request again: the stored deck, no new question; refresh builds again.
        var again = await PostAsync(client, "/api/decks/build", request, ContractsJsonContext.Default.BuildDeckRequest, ContractsJsonContext.Default.DesignResponse);
        Assert.Equal("ready", again.Status);
        Assert.Equal(design.Cards, again.Design!.Cards);
        Assert.Equal(calls + 2, _factory.Claude.Calls);
        var refreshed = await PostAsync(client, "/api/decks/build", request with { Refresh = true }, ContractsJsonContext.Default.BuildDeckRequest, ContractsJsonContext.Default.DesignResponse);
        Assert.Equal("running", refreshed.Status);
        Assert.Equal("done", (await WaitAsync(client, refreshed.JobId!)).Status);

        using (var noSource = await client.PostAsync("/api/decks/build", JsonContent.Create(request with { Text = null }, ContractsJsonContext.Default.BuildDeckRequest)))
            Assert.Equal(HttpStatusCode.BadRequest, noSource.StatusCode);
        using (var noCards = await client.PostAsync("/api/decks/build", JsonContent.Create(request with { Text = "4 Qqq Zzz Wwww" }, ContractsJsonContext.Default.BuildDeckRequest)))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, noCards.StatusCode);
        using (var badBudget = await client.PostAsync("/api/decks/build", JsonContent.Create(request with { Budget = new WildcardsDto(-1, 0, 0, 0) }, ContractsJsonContext.Default.BuildDeckRequest)))
            Assert.Equal(HttpStatusCode.BadRequest, badBudget.StatusCode);
    }

    [Fact]
    public async Task SuggestBringsInCheckedCardsForADeckSoFar()
    {
        _factory.Claude.Answer = (schema, input) =>
        {
            Assert.Contains("\"changes\"", schema);
            Assert.Contains("The deck has no plan yet", input);
            return JsonDocument.Parse($$"""
                {"name":"Sacrifice","pace":"midrange","plan":"Sacrifice creatures for value.","engine":[],"lands":24,
                 "changes":[
                   {"add":"{{FakeClaude.IdOf(input, "Viscera Seer")}}","copies":4,"remove":[],"roles":["engine"],"why":"The sacrifice outlet."},
                   {"add":"{{FakeClaude.IdOf(input, "Blood Artist")}}","copies":4,"remove":[],"roles":["engine"],"why":"Drains on every death."}],
                 "notes":[]}
                """).RootElement;
        };
        using var client = Client();
        var request = new SuggestRequest("4 Doom Blade\n4 Viscera Seer\n4 Blood Artist", null, null, "en", "", [new("Doom Blade", 4)], ["Doom Blade"], null, null, 6);
        var started = await PostAsync(client, "/api/decks/suggest", request, ContractsJsonContext.Default.SuggestRequest, ContractsJsonContext.Default.ChangesResponse);
        Assert.Equal("running", started.Status);
        var job = await WaitAsync(client, started.JobId!);
        Assert.True(job.Status == "done", job.Error);
        var changes = job.Changes!;
        // At most six copies in all: four Seers, then two Artists.
        Assert.Equal([("Viscera Seer", 4, 4), ("Blood Artist", 2, 4)], changes.Changes.Select(c => (c.Card.Name, c.Copies, c.Owned)));
        Assert.All(changes.Changes, c => Assert.Empty(c.Out));
        Assert.Equal("B", changes.Colors);
        Assert.True(changes.Free > 0);
        Assert.Equal("Sacrifice creatures for value.", changes.Plan.Plan);
        Assert.Contains(changes.Plan.Notes, n => n.Name == "Blood Artist" && n.Why == "Drains on every death.");

        using var bad = await client.PostAsync("/api/decks/suggest", JsonContent.Create(request with { MaxCopies = 0 }, ContractsJsonContext.Default.SuggestRequest));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task SuggestRevisesTheChangesWithThePlayersComments()
    {
        var asked = "";
        _factory.Claude.Answer = (schema, input) =>
        {
            asked = input;
            return JsonDocument.Parse($$"""
                {"name":"Sacrifice","pace":"midrange","plan":"Sacrifice creatures for value.","engine":[],"lands":24,
                 "changes":[{"add":"{{FakeClaude.IdOf(input, "Viscera Seer")}}","copies":2,"remove":[],"roles":["engine"],"why":"The sacrifice outlet."}],
                 "notes":[]}
                """).RootElement;
        };
        using var client = Client();
        var request = new SuggestRequest("4 Doom Blade\n4 Viscera Seer\n4 Blood Artist", null, null, "en", "", [new("Doom Blade", 4)], ["Doom Blade"], null, null, 6, "a sacrifice engine");
        var first = await PostAsync(client, "/api/decks/suggest", request, ContractsJsonContext.Default.SuggestRequest, ContractsJsonContext.Default.ChangesResponse);
        Assert.Equal("done", (await WaitAsync(client, first.JobId!)).Status);
        Assert.DoesNotContain("earlier suggestions", asked);

        // The player comments: the question with the round is a new one, and reads the comments back to Claude.
        var round = new SuggestRoundDto([new CommentedChangeDto("Viscera Seer", 2, [], Made: false, Comment: "Only two, please.")], "  More removal. ");
        var calls = _factory.Claude.Calls;
        var revised = await PostAsync(client, "/api/decks/suggest", request with { Rounds = [round] }, ContractsJsonContext.Default.SuggestRequest, ContractsJsonContext.Default.ChangesResponse);
        Assert.Equal("running", revised.Status);
        var job = await WaitAsync(client, revised.JobId!);
        Assert.True(job.Status == "done", job.Error);
        Assert.Equal(calls + 1, _factory.Claude.Calls);
        Assert.Contains($"- 2 [[{FakeClaude.IdOf(asked, "Viscera Seer")}]] in: not made. The player: \"Only two, please.\"\n", asked);
        Assert.Contains("The player on all of them: \"More removal.\"\n", asked);
        Assert.Equal([("Viscera Seer", 2)], job.Changes!.Changes.Select(c => (c.Card.Name, c.Copies)));

        // The same comments again: the stored revision.
        var again = await PostAsync(client, "/api/decks/suggest", request with { Rounds = [round] }, ContractsJsonContext.Default.SuggestRequest, ContractsJsonContext.Default.ChangesResponse);
        Assert.Equal("ready", again.Status);
        Assert.Equal(calls + 1, _factory.Claude.Calls);

        var tooLong = round with { Changes = [round.Changes[0] with { Comment = new string('x', DeckToolsEndpoints.MaxRequestChars + 1) }] };
        using var bad = await client.PostAsync("/api/decks/suggest", JsonContent.Create(request with { Rounds = [tooLong] }, ContractsJsonContext.Default.SuggestRequest));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task IdeasNameTheDecksTheCollectionSupports()
    {
        _factory.Claude.Answer = (schema, input) =>
        {
            Assert.Contains("\"ideas\"", schema);
            return JsonDocument.Parse($$"""
                {"ideas":[{"name":"Black Sacrifice","colors":"B","pace":"midrange","pitch":"Seer and Artist.",
                  "keyCards":["{{FakeClaude.IdOf(input, "Viscera Seer")}}","{{FakeClaude.IdOf(input, "Blood Artist")}}"],"request":"Sacrifice with Blood Artist"}]}
                """).RootElement;
        };
        using var client = Client();
        var started = await PostAsync(client, "/api/decks/ideas", new IdeasRequest("4 Viscera Seer\n4 Blood Artist\n4 Doom Blade", null, null, null, "en"),
            ContractsJsonContext.Default.IdeasRequest, ContractsJsonContext.Default.IdeasResponse);
        var job = await WaitAsync(client, started.JobId!);
        var idea = Assert.Single(job.Ideas!.Ideas);
        Assert.Equal(("Black Sacrifice", "B", "Sacrifice with Blood Artist"), (idea.Name, idea.Colors, idea.Request));
        Assert.Equal(["Viscera Seer", "Blood Artist"], idea.KeyCards);
    }

    [Fact]
    public async Task ClaudeWritesTheGuideOnceWithCardsFromTheDeckOnly()
    {
        _factory.Claude.Answer = (_, input) =>
        {
            Assert.Contains("c1 · 4× Viscera Seer", input);
            Assert.Contains("Sacrifice a creature: Scry 1.", input);
            Assert.Contains("Plan: Sacrifice for value.", input);
            Assert.Contains("Role: engine; The outlet.", input);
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
        var plan = new DeckPlanDto("Sacrifice", "midrange", "Sacrifice for value.", [], 24, [new CardNoteDto("Viscera Seer", ["engine"], "The outlet.")]);
        var request = new GuideRequest(null, "en", List(), plan);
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
    public async Task WithoutClaudeNothingIsAsked()
    {
        using var factory = new ClaudeApiFactory();
        await ((IAsyncLifetime)factory).InitializeAsync();
        factory.Claude.Available = false;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        var guide = await PostAsync(client, "/api/decks/guide", new GuideRequest(null, "pl", List()), ContractsJsonContext.Default.GuideRequest, ContractsJsonContext.Default.GuideResponse);
        Assert.Equal("unavailable", guide.Status);
        var build = await PostAsync(client, "/api/decks/build", new BuildDeckRequest("4 Wrath of God", null, "", null, null, null, "en"),
            ContractsJsonContext.Default.BuildDeckRequest, ContractsJsonContext.Default.DesignResponse);
        Assert.Equal("unavailable", build.Status);
        Assert.Equal(0, factory.Claude.Calls);
        await ((IAsyncLifetime)factory).DisposeAsync();
    }

    [Fact]
    public async Task CompletingADeckAddsLandsInItsColorsAndChecksIt()
    {
        using var client = Client();
        var deck = await PostAsync(client, "/api/decks/complete", new CompleteDeckRequest("2 Wrath of God", null, null, "en", "", [new("Wrath of God", 2)], Lands: true),
            ContractsJsonContext.Default.CompleteDeckRequest, ContractsJsonContext.Default.DeckDto);
        // White from Wrath of God, whose pips ask for Plains (the fixture's only basic): a land of the deck like any other, owned as basics are.
        Assert.Equal("W", deck.Colors);
        var plains = Assert.Single(deck.Lands, e => e.Name == "Plains");
        Assert.True(plains.Copies > 0);
        Assert.Equal(plains.Copies, plains.Owned);
        Assert.Equal(2, deck.Creatures.Concat(deck.Spells).Sum(e => e.Copies));
        Assert.Equal(2, deck.Spells.Single().Owned);
        Assert.Contains(deck.Warnings, w => w.Kind == "size");

        // Kept as chosen, with a plan: the roles and reasons come with the cards.
        var plan = new DeckPlanDto("Wrath", "control", "Wipe.", [], 24, [new CardNoteDto("Wrath of God", ["interaction"], "Clears the board.")]);
        var kept = await PostAsync(client, "/api/decks/complete", new CompleteDeckRequest(null, null, null, "en", "", [new("Wrath of God", 2)], Lands: false, Plan: plan),
            ContractsJsonContext.Default.CompleteDeckRequest, ContractsJsonContext.Default.DeckDto);
        Assert.Empty(kept.Lands);
        var wrath = kept.Spells.Single();
        Assert.Equal(["interaction"], wrath.Roles);
        Assert.Equal(("Clears the board.", 0), (wrath.Why, wrath.Owned));
        Assert.Equal(2, kept.Interaction);

        // Lands are added only when asked.
        var unasked = await PostAsync(client, "/api/decks/complete", new CompleteDeckRequest(null, null, null, "en", "W", [new("Wrath of God", 2)]),
            ContractsJsonContext.Default.CompleteDeckRequest, ContractsJsonContext.Default.DeckDto);
        Assert.Empty(unasked.Lands);
    }

    [Fact]
    public async Task ThePlayersBasicLandsStayAsTheySetThem()
    {
        using var client = Client();
        async Task<DeckDto> CompleteAsync(int plains, bool? lands = null, int? landCount = null)
            => await PostAsync(client, "/api/decks/complete", new CompleteDeckRequest("4 Wrath of God", null, null, "en", "", [new("Wrath of God", 4), new("Plains", plains)], Lands: lands, LandCount: landCount),
                ContractsJsonContext.Default.CompleteDeckRequest, ContractsJsonContext.Default.DeckDto);

        // 30 Plains: any number of a basic land, none of them to craft, all of them lands and white sources.
        var deck = await CompleteAsync(30);
        var plains = Assert.Single(deck.Lands);
        Assert.Equal(("Plains", 30, 30), (plains.Name, plains.Copies, plains.Owned));
        Assert.Equal((30, 30), (deck.LandCount, deck.Sources.Single(s => s.Color == "W").Count));
        Assert.DoesNotContain(deck.Warnings, w => w.Text.Contains("Plains"));
        Assert.Contains("30 Plains", deck.Export.Arena);
        Assert.Contains("30 Plains", deck.Export.Moxfield);

        // Edit as text: the export read back is the same deck.
        var parsed = await PostAsync(client, "/api/decks/parse", new ParseDeckRequest(deck.Export.Arena), ContractsJsonContext.Default.ParseDeckRequest, ContractsJsonContext.Default.ParsedDeckDto);
        Assert.Equal([new DeckCardDto("Wrath of God", 4), new DeckCardDto("Plains", 30)], parsed.Cards);

        // A mana base asked for adds to the player's Plains, and never takes any away.
        Assert.Equal(34, (await CompleteAsync(30, lands: true, landCount: 34)).Lands.Single().Copies);
        Assert.Equal(30, (await CompleteAsync(30, lands: true, landCount: 20)).Lands.Single().Copies);
    }

    [Fact]
    public async Task ReadsAPastedDeckListWithoutKeepingIt()
    {
        const string list = "About\nName Bolt Control\n\nDeck\n4 A-Lightning Bolt\n2 Doom Blade (M12) 92\n2 doom blade (M12) 92\n1 No Such Card (FDN) 1\n7 Plains (M21) 262\n\nSideboard\n2 Viscera Seer (M11) 118\n";
        using var client = Client();
        var parsed = await PostAsync(client, "/api/decks/parse", new ParseDeckRequest(list), ContractsJsonContext.Default.ParseDeckRequest, ContractsJsonContext.Default.ParsedDeckDto);
        // The list names itself; Arena's rebalanced "A-" card is the paper card; one card on two lines is one entry; basics stay.
        Assert.Equal("Bolt Control", parsed.Name);
        Assert.Equal([new DeckCardDto("Lightning Bolt", 4), new DeckCardDto("Doom Blade", 4), new DeckCardDto("Plains", 7)], parsed.Cards);
        Assert.Equal([new DeckCardDto("Viscera Seer", 2)], parsed.Sideboard);
        Assert.Equal([("No Such Card", 1)], parsed.Unmatched.Select(u => (u.Name, u.Quantity)));

        using (var empty = await client.PostAsync("/api/decks/parse", JsonContent.Create(new ParseDeckRequest(""), ContractsJsonContext.Default.ParseDeckRequest)))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
        using (var unknown = await client.PostAsync("/api/decks/parse", JsonContent.Create(new ParseDeckRequest("Deck\n4 Qqq Zzz Wwww\n"), ContractsJsonContext.Default.ParseDeckRequest)))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }

    [Fact]
    public async Task SignedInUsersKeepDecksWithTheirPlans()
    {
        await _factory.EnsureTestUserAsync();
        // Without sign-in, this machine keeps decks in the local account; another machine is anonymous and keeps them on its device.
        using (var local = Client())
        using (var mine = await local.GetAsync("/api/custom-decks"))
            Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        using (var remote = _factory.FromAnotherMachine())
        using (var anonymous = remote.CreateClient())
        using (var denied = await anonymous.GetAsync("/api/custom-decks"))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var client = Client(signedIn: true);
        CustomDeckDto created;
        using (var post = await client.PostAsync("/api/custom-decks", JsonContent.Create(new SaveCustomDeckRequest("Deck 1", "", [], []), ContractsJsonContext.Default.SaveCustomDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = (await post.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;
            Assert.Empty(created.Cards);
            Assert.Null(created.Plan);
        }

        // Card names are made canonical; pins keep only cards of the deck; colors are W U B R G; the plan comes back as kept, its unknown roles left out.
        var plan = new DeckPlanDto("Vampires", "aggro", "Drain them.", [new EnginePackageDto("Deaths", ["Viscera Seer"], ["Blood Artist"], "Each sacrifice drains.")], 22,
            [new CardNoteDto("Blood Artist", ["engine", "nonsense"], "Drains.")]);
        using (var put = await client.PutAsync($"/api/custom-decks/{created.Id}", JsonContent.Create(
                   new SaveCustomDeckRequest("Vampires", "u", [new("blood artist", 4), new("Plains", 23)], ["Blood Artist", "Doom Blade"], null, plan), ContractsJsonContext.Default.SaveCustomDeckRequest)))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var saved = (await put.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CustomDeckDto))!;
            Assert.Equal(("Vampires", "U"), (saved.Name, saved.Colors));
            Assert.Equal([new DeckCardDto("Blood Artist", 4), new DeckCardDto("Plains", 23)], saved.Cards);
            Assert.Equal(["Blood Artist"], saved.Pinned);
            Assert.Equal(("aggro", "Drain them.", 22), (saved.Plan!.Pace, saved.Plan.Plan, saved.Plan.Lands));
            Assert.Equal(["engine"], saved.Plan.Notes.Single().Roles);
            Assert.Equal(["Blood Artist"], saved.Plan.Engine.Single().Payoffs);
        }
        using (var bad = await client.PutAsync($"/api/custom-decks/{created.Id}", JsonContent.Create(new SaveCustomDeckRequest("", null, null, null), ContractsJsonContext.Default.SaveCustomDeckRequest)))
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var list = await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto);
        Assert.Contains(list!, d => d.Id == created.Id && d.Name == "Vampires" && d.Plan?.Name == "Vampires");

        using (var delete = await client.DeleteAsync($"/api/custom-decks/{created.Id}"))
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync("/api/custom-decks", ContractsJsonContext.Default.IReadOnlyListCustomDeckDto))!, d => d.Id == created.Id);
    }
}

public class DesignedDecksMigrationTests
{
    [Fact]
    public async Task ChangedThemeDecksBecomeDecksOfTheirOwn()
    {
        var path = Path.Combine(Path.GetTempPath(), "deckbuilder-migrate-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
            await using (var db = new AppDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync("20260925225832_AddCustomDeckFormat");
                // Guids as EF Core keeps them in SQLite: upper-case text.
                var user = Guid.NewGuid().ToString().ToUpperInvariant();
                const string cards = """[{"name":"Plains","copies":60}]""";
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Users (Id, Email, DisplayName, CreatedAt, LastLoginAt) VALUES ({user}, 'a@example.com', 'A', '2026-09-01 00:00:00', '2026-09-01 00:00:00')");
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO SavedDecks (UserId, UnitId, Format, CardsJson, CreatedAt, UpdatedAt) VALUES ({user}, 'typal-cat-WR', 'standard', {cards}, '2026-09-02 00:00:00', '2026-09-03 00:00:00')");
                await db.Database.MigrateAsync();
            }
            await using (var db = new AppDbContext(options))
            {
                var deck = await db.CustomDecks.SingleAsync();
                Assert.Equal(("Saved deck typal-cat-WR", "standard", "[]"), (deck.Name, deck.Format, deck.PinnedJson));
                Assert.Contains("Plains", deck.CardsJson);
                Assert.Null(deck.PlanJson);
                Assert.Equal(new DateTime(2026, 9, 3, 0, 0, 0, DateTimeKind.Utc), deck.UpdatedAt);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}
