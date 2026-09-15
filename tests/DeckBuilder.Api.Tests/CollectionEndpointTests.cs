using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using DeckBuilder.Contracts;

namespace DeckBuilder.Api.Tests;

public class CollectionEndpointTests : IClassFixture<IndexedApiFactory>
{
    private readonly IndexedApiFactory _factory;

    public CollectionEndpointTests(IndexedApiFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> SignedInAsync()
    {
        await _factory.EnsureTestUserAsync();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        return client;
    }

    private static HttpRequestMessage Json<T>(HttpMethod method, string path, T body, JsonTypeInfo<T> typeInfo)
        => new(method, path) { Content = JsonContent.Create(body, typeInfo) };

    private static async Task<CollectionDetail> CreateAsync(HttpClient client, string name, string? kind = null)
    {
        using var response = await client.SendAsync(Json(HttpMethod.Post, "/api/collections", new SaveCollectionRequest(name, kind), ContractsJsonContext.Default.SaveCollectionRequest));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionDetail))!;
    }

    [Fact]
    public async Task CollectionsRequireASignedInUser()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        using var list = await client.GetAsync("/api/collections");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);

        using var analyze = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, null, "en", 0, [Guid.NewGuid()]), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.Unauthorized, analyze.StatusCode);
    }

    [Fact]
    public async Task CreateImportEditAndDeleteACollection()
    {
        using var client = await SignedInAsync();
        var created = await CreateAsync(client, "  Angels  ", "deck");
        Assert.Equal("Angels", created.Name);
        Assert.Equal("deck", created.Kind);
        Assert.Empty(created.Cards);

        var list = await client.GetFromJsonAsync("/api/collections", ContractsJsonContext.Default.IReadOnlyListCollectionSummary);
        Assert.Contains(list!, c => c.Id == created.Id && c.CardCount == 0);

        // Import: matched cards are stored by canonical name, unmatched rows are only reported.
        using var import = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/import",
            new ImportRequest("4 Lightning Bolt\n2 Doom Blad\n1 Totally Unknown Card\n", null, null), ContractsJsonContext.Default.ImportRequest));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var imported = (await import.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult))!;
        Assert.Equal(2, imported.Collection.CardCount);
        Assert.Equal(6, imported.Collection.CopyCount);
        Assert.Single(imported.Report.Fuzzy);
        Assert.Single(imported.Report.Unmatched);
        var blade = Assert.Single(imported.Collection.Cards, c => c.Name == "Doom Blade");
        Assert.Equal(2, blade.Quantity);
        Assert.StartsWith("https://cards.scryfall.io/small/front/", blade.Image);

        // Merge adds copies; replace starts over.
        using var merge = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/import",
            new ImportRequest("1 Lightning Bolt\n1 Viscera Seer\n", null, "merge"), ContractsJsonContext.Default.ImportRequest));
        var merged = (await merge.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult))!;
        Assert.Equal(3, merged.Collection.CardCount);
        Assert.Equal(5, merged.Collection.Cards.Single(c => c.Name == "Lightning Bolt").Quantity);

        using var replace = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/import",
            new ImportRequest("3 Viscera Seer\n", null, "replace"), ContractsJsonContext.Default.ImportRequest));
        var replaced = (await replace.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult))!;
        Assert.Equal("Viscera Seer", Assert.Single(replaced.Collection.Cards).Name);
        Assert.Equal(3, replaced.Collection.CopyCount);

        // Cards by hand: exact and fuzzy names, zero removes, unknown names are refused.
        using var set = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards", new SetCardRequest("blood artst", 2), ContractsJsonContext.Default.SetCardRequest));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var card = (await set.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionCardDto))!;
        Assert.Equal("Blood Artist", card.Name);
        Assert.Equal(2, card.Quantity);

        using var unknown = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards", new SetCardRequest("Not A Real Card Name", 1), ContractsJsonContext.Default.SetCardRequest));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);

        using var removeByZero = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards", new SetCardRequest("Blood Artist", 0), ContractsJsonContext.Default.SetCardRequest));
        Assert.Equal(HttpStatusCode.NoContent, removeByZero.StatusCode);

        var detail = (await client.GetFromJsonAsync($"/api/collections/{created.Id}", ContractsJsonContext.Default.CollectionDetail))!;
        var seer = Assert.Single(detail.Cards);
        using var remove = await client.DeleteAsync($"/api/collections/{created.Id}/cards/{seer.Id}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Rename, then delete.
        using var rename = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}", new SaveCollectionRequest("Angels v2", "binder"), ContractsJsonContext.Default.SaveCollectionRequest));
        var renamed = (await rename.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionDetail))!;
        Assert.Equal("Angels v2", renamed.Name);
        Assert.Equal("binder", renamed.Kind);

        using var delete = await client.DeleteAsync($"/api/collections/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var gone = await client.GetAsync($"/api/collections/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task AnalysisAddsUpTheChosenCollections()
    {
        using var client = await SignedInAsync();
        var binder = await CreateAsync(client, "Binder");
        var deck = await CreateAsync(client, "Bolts", "deck");
        using (await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{binder.Id}/import", new ImportRequest("2 Lightning Bolt\n1 Doom Blade\n", null, null), ContractsJsonContext.Default.ImportRequest))) { }
        using (await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{deck.Id}/import", new ImportRequest("3 Lightning Bolt\n", null, null), ContractsJsonContext.Default.ImportRequest))) { }

        using var response = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, null, "en", 0, [binder.Id, deck.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Null(result.Error);
        Assert.Equal("collections", result.Parsed.ProviderId);
        Assert.Equal(2, result.Report.MatchedCards);
        Assert.Equal(6, result.Report.MatchedCopies);

        using var onlyDeck = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, null, "en", 0, [deck.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        var deckOnly = (await onlyDeck.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Equal(3, deckOnly.Report.MatchedCopies);

        // An empty selection is reported like an empty paste.
        var empty = await CreateAsync(client, "Empty");
        using var none = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, null, "en", 0, [empty.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        var emptyResult = (await none.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Equal("empty", emptyResult.Error);
    }

    [Fact]
    public async Task CardSearchFindsNamesByPrefix()
    {
        using var client = _factory.CreateClient();
        var result = await client.GetFromJsonAsync("/api/cards/search?q=light&limit=5", ContractsJsonContext.Default.CardSearchResult);
        Assert.NotNull(result);
        Assert.Contains("Lightning Bolt", result.Names);
        var none = await client.GetFromJsonAsync("/api/cards/search?q=zzzz", ContractsJsonContext.Default.CardSearchResult);
        Assert.Empty(none!.Names);
    }
}
