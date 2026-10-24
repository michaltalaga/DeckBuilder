using System.Net;
using System.Net.Http.Json;
using DeckBuilder.Contracts;

namespace DeckBuilder.Api.Tests;

public class AnalyzeEndpointTests : IClassFixture<IndexedApiFactory>
{
    private readonly IndexedApiFactory _factory;

    public AnalyzeEndpointTests(IndexedApiFactory factory)
    {
        _factory = factory;
    }

    private static HttpRequestMessage Post<T>(string path, T body, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body, typeInfo) };
        message.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return message;
    }

    [Fact]
    public async Task AnalyzeReturnsTheReportOfWhatTheCardsMatched()
    {
        using var client = _factory.CreateClient();
        var text = "4 Lightning Bolt\n4 Viscera Seer\n4 Blood Artist\n2 Doom Blade\n1 Bonecrusher Giant\n1 Totally Unknown Card\n";
        using var message = Post("/api/decks/analyze", new AnalyzeRequest(text, null, "pl"), ContractsJsonContext.Default.AnalyzeRequest);
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Null(result.Error);
        Assert.Equal("pl", result.Lang);
        Assert.NotEmpty(result.IndexVersion);
        Assert.Equal("text", result.Parsed.ProviderId);
        Assert.Equal(6, result.Report.TotalRows);
        Assert.Equal(5, result.Report.MatchedCards);
        Assert.Equal(15, result.Report.MatchedCopies);
        var unmatched = Assert.Single(result.Report.Unmatched);
        Assert.Equal("Totally Unknown Card", unmatched.Name);
    }

    [Fact]
    public async Task AnalyzeReportsParseErrorsInsteadOfFailing()
    {
        using var client = _factory.CreateClient();
        using var message = Post("/api/decks/analyze", new AnalyzeRequest("   ", null, "en"), ContractsJsonContext.Default.AnalyzeRequest);
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Equal("empty", result.Error);
    }

    [Fact]
    public async Task AnalyzeUnderstandsTheCompactArenaJson()
    {
        using var client = _factory.CreateClient();
        var text = "{\"source\":\"mtga\",\"cards\":{\"70001\":4,\"70004\":1}}";
        using var message = Post("/api/decks/analyze", new AnalyzeRequest(text, null, "en"), ContractsJsonContext.Default.AnalyzeRequest);
        using var response = await client.SendAsync(message);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Null(result.Error);
        Assert.Equal("arena", result.Parsed.ProviderId);
        Assert.Equal(1, result.Report.MatchedCards);
        Assert.Equal("Arena #70004", Assert.Single(result.Report.Unmatched).Name);
    }

    private static async Task<IReadOnlyList<DeckCardDto>> OwnedAsync(HttpClient client, AnalyzeRequest request)
    {
        using var response = await client.SendAsync(Post("/api/decks/owned", request, ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.IReadOnlyListDeckCardDto))!;
    }

    [Fact]
    public async Task OwnedCopiesAreEveryCopyThePlayerHasAsTheDeckCountsThem()
    {
        using var client = _factory.CreateClient();
        // Two lines of one card are one card with the copies of both.
        const string text = "2 Lightning Bolt\n1 Lightning Bolt (M10) 146\n3 Doom Blade\n1 Totally Unknown Card\n";
        var owned = await OwnedAsync(client, new AnalyzeRequest(text, null, "en"));
        Assert.Equal([new DeckCardDto("Doom Blade", 3), new DeckCardDto("Lightning Bolt", 3)], owned);

        // A deck of the same source counts the same copies: all the player has, not only the ones the deck plays.
        using var completed = await client.SendAsync(Post("/api/decks/complete",
            new CompleteDeckRequest(text, null, null, "en", "", [new("Lightning Bolt", 2), new("Wrath of God", 1)], Lands: false), ContractsJsonContext.Default.CompleteDeckRequest));
        var deck = (await completed.Content.ReadFromJsonAsync(ContractsJsonContext.Default.DeckDto))!;
        Assert.Equal([("Lightning Bolt", 2, 3), ("Wrath of God", 1, 0)], deck.Spells.Select(e => (e.Name, e.Copies, e.Owned)));

        // Text that is not a collection owns nothing; without a source there is nothing to count.
        Assert.Empty(await OwnedAsync(client, new AnalyzeRequest("   ", null, "en")));
        using var none = await client.SendAsync(Post("/api/decks/owned", new AnalyzeRequest(null, null, "en"), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task OwnedCopiesAddUpTheStoredCollectionsGiven()
    {
        await _factory.EnsureTestUserAsync();
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        async Task<Guid> CollectionAsync(string name, string cards)
        {
            using var created = await client.SendAsync(Post("/api/collections", new SaveCollectionRequest(name, null), ContractsJsonContext.Default.SaveCollectionRequest));
            var id = (await created.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionSummary))!.Id;
            using var imported = await client.SendAsync(Post($"/api/collections/{id}/import", new ImportRequest(cards, null, null), ContractsJsonContext.Default.ImportRequest));
            Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
            return id;
        }
        var binder = await CollectionAsync("Owned binder", "3 Doom Blade\n");
        var box = await CollectionAsync("Owned box", "1 Doom Blade\n2 Wrath of God\n");

        Assert.Equal([new DeckCardDto("Doom Blade", 4), new DeckCardDto("Wrath of God", 2)], await OwnedAsync(client, new AnalyzeRequest(null, null, "en", [binder, box])));
        Assert.Equal([new DeckCardDto("Doom Blade", 3)], await OwnedAsync(client, new AnalyzeRequest(null, null, "en", [binder])));

        // On a server without sign-in, requests from this machine are the local account; without it they are anonymous.
        using var withoutLocalAccount = _factory.WithWebHostBuilder(builder => builder.UseSetting("Authentication:LocalAccount", "false"));
        using var anonymous = withoutLocalAccount.CreateClient();
        using var refused = await anonymous.SendAsync(Post("/api/decks/owned", new AnalyzeRequest(null, null, "en", [binder]), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task AnalyzeRequiresTheXhrHeader()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/decks/analyze", new AnalyzeRequest("4 Lightning Bolt", null, null), ContractsJsonContext.Default.AnalyzeRequest);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
