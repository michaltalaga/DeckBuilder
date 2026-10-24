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

    private static async Task<CollectionSummary> CreateAsync(HttpClient client, string name, string? kind = null)
    {
        using var response = await client.SendAsync(Json(HttpMethod.Post, "/api/collections", new SaveCollectionRequest(name, kind), ContractsJsonContext.Default.SaveCollectionRequest));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionSummary))!;
    }

    private static async Task<CollectionDetail> ImportAsync(HttpClient client, Guid id, string text, string? mode = null)
    {
        using var response = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{id}/import", new ImportRequest(text, null, mode), ContractsJsonContext.Default.ImportRequest));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult))!.Collection;
    }

    private static async Task<CardChangeResult> ChangeAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CardChangeResult))!;
    }

    [Fact]
    public async Task CollectionsNeedAnAccount()
    {
        // A server without sign-in has an account for its own machine only: a request from another one is anonymous.
        using var remote = _factory.FromAnotherMachine();
        using var client = remote.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        using var list = await client.GetAsync("/api/collections");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);

        using var find = await client.GetAsync("/api/collections/find?q=bolt");
        Assert.Equal(HttpStatusCode.Unauthorized, find.StatusCode);

        using var analyze = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, "en", [Guid.NewGuid()]), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.Unauthorized, analyze.StatusCode);
    }

    [Fact]
    public async Task WithoutSignInThisMachineKeepsCollectionsInTheLocalAccount()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        var created = await CreateAsync(client, "Local binder");
        Assert.Equal(4, (await ImportAsync(client, created.Id, "4 Lightning Bolt\n")).CopyCount);
        var list = await client.GetFromJsonAsync("/api/collections", ContractsJsonContext.Default.IReadOnlyListCollectionSummary);
        Assert.Equal(4, Assert.Single(list!, c => c.Id == created.Id).CopyCount);

        // The local account's collections are its own: a signed-in user does not see them.
        using var signedIn = await SignedInAsync();
        var theirs = await signedIn.GetFromJsonAsync("/api/collections", ContractsJsonContext.Default.IReadOnlyListCollectionSummary);
        Assert.DoesNotContain(theirs!, c => c.Id == created.Id);
    }

    [Fact]
    public async Task CreateImportEditAndDeleteACollection()
    {
        using var client = await SignedInAsync();
        var created = await CreateAsync(client, "  Angels  ", "deck");
        Assert.Equal("Angels", created.Name);
        Assert.Equal("deck", created.Kind);
        Assert.Equal(0, created.CardCount);

        var list = await client.GetFromJsonAsync("/api/collections", ContractsJsonContext.Default.IReadOnlyListCollectionSummary);
        var listed = Assert.Single(list!, c => c.Id == created.Id);
        Assert.Equal(0, listed.CardCount);
        // Read back from SQLite as UTC, like the value the create call returned.
        Assert.Equal(DateTimeKind.Utc, listed.UpdatedAt.Kind);
        Assert.Equal(created.UpdatedAt, listed.UpdatedAt);

        // Import: matched cards are stored by canonical name, unmatched rows are only reported.
        using var import = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/import",
            new ImportRequest("4 Lightning Bolt\n2 Doom Blad\n1 Totally Unknown Card\n", null, null), ContractsJsonContext.Default.ImportRequest));
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var imported = (await import.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult))!;
        Assert.Equal(2, imported.Collection.CardCount);
        Assert.Equal(6, imported.Collection.CopyCount);
        Assert.Single(imported.Report.Fuzzy);
        Assert.Single(imported.Report.Unmatched);

        // Every card carries what the collection views filter and sort on.
        var blade = Assert.Single(imported.Collection.Cards, c => c.Name == "Doom Blade");
        Assert.Equal(2, blade.Quantity);
        Assert.Equal("{1}{B}", blade.ManaCost);
        Assert.Equal("Instant", blade.TypeLine);
        Assert.Equal("B", blade.Colors);
        Assert.Equal(2, blade.ManaValue);
        Assert.Equal("instant", blade.Group);
        Assert.StartsWith("https://cards.scryfall.io/small/front/", blade.Image);
        Assert.StartsWith("https://cards.scryfall.io/normal/front/", blade.ImageLarge);
        Assert.Null(blade.ImageBack);

        // Merge adds copies; replace starts over.
        var merged = await ImportAsync(client, created.Id, "1 Lightning Bolt\n1 Viscera Seer\n", "merge");
        Assert.Equal(3, merged.CardCount);
        Assert.Equal(5, merged.Cards.Single(c => c.Name == "Lightning Bolt").Quantity);
        Assert.Equal("creature", merged.Cards.Single(c => c.Name == "Viscera Seer").Group);

        var replaced = await ImportAsync(client, created.Id, "3 Viscera Seer\n", "replace");
        Assert.Equal("Viscera Seer", Assert.Single(replaced.Cards).Name);
        Assert.Equal(3, replaced.CopyCount);

        // Cards by hand: names are matched exactly or by a close spelling, and adding again adds copies.
        var added = await ChangeAsync(await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/cards", new AddCardRequest("blood artst", 2), ContractsJsonContext.Default.AddCardRequest)));
        Assert.Equal("Blood Artist", added.Card!.Name);
        Assert.Equal(2, added.Card.Quantity);
        Assert.Equal(2, added.Collection.CardCount);
        Assert.Equal(5, added.Collection.CopyCount);

        var again = await ChangeAsync(await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/cards", new AddCardRequest("Blood Artist", 1), ContractsJsonContext.Default.AddCardRequest)));
        Assert.Equal(added.Card.Id, again.Card!.Id);
        Assert.Equal(3, again.Card.Quantity);

        using var unknown = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{created.Id}/cards", new AddCardRequest("Not A Real Card Name", 1), ContractsJsonContext.Default.AddCardRequest));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);

        // Set copies of a card; zero removes it, and so does DELETE.
        var set = await ChangeAsync(await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards/{again.Card.Id}", new SetQuantityRequest(7), ContractsJsonContext.Default.SetQuantityRequest)));
        Assert.Equal(7, set.Card!.Quantity);
        Assert.Equal(10, set.Collection.CopyCount);

        var zero = await ChangeAsync(await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards/{again.Card.Id}", new SetQuantityRequest(0), ContractsJsonContext.Default.SetQuantityRequest)));
        Assert.Null(zero.Card);
        Assert.Equal(1, zero.Collection.CardCount);

        using var missing = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}/cards/{again.Card.Id}", new SetQuantityRequest(1), ContractsJsonContext.Default.SetQuantityRequest));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var detail = (await client.GetFromJsonAsync($"/api/collections/{created.Id}", ContractsJsonContext.Default.CollectionDetail))!;
        var seer = Assert.Single(detail.Cards);
        var removed = await ChangeAsync(await client.DeleteAsync($"/api/collections/{created.Id}/cards/{seer.Id}"));
        Assert.Null(removed.Card);
        Assert.Equal(0, removed.Collection.CopyCount);

        // Rename, then delete.
        using var rename = await client.SendAsync(Json(HttpMethod.Put, $"/api/collections/{created.Id}", new SaveCollectionRequest("Angels v2", "binder"), ContractsJsonContext.Default.SaveCollectionRequest));
        var renamed = (await rename.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionSummary))!;
        Assert.Equal("Angels v2", renamed.Name);
        Assert.Equal("binder", renamed.Kind);

        using var delete = await client.DeleteAsync($"/api/collections/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var gone = await client.GetAsync($"/api/collections/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task MoveCopiesBetweenCollections()
    {
        using var client = await SignedInAsync();
        var binder = await CreateAsync(client, "Move binder");
        var deck = await CreateAsync(client, "Move deck", "deck");
        var bolt = (await ImportAsync(client, binder.Id, "4 Lightning Bolt\n")).Cards.Single();
        await ImportAsync(client, deck.Id, "1 Lightning Bolt\n");

        using var move = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{binder.Id}/cards/{bolt.Id}/move", new MoveCardRequest(deck.Id, 3), ContractsJsonContext.Default.MoveCardRequest));
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        var moved = (await move.Content.ReadFromJsonAsync(ContractsJsonContext.Default.MoveCardResult))!;
        Assert.Equal(1, moved.From.Card!.Quantity);
        Assert.Equal(1, moved.From.Collection.CopyCount);
        Assert.Equal(4, moved.To.Card!.Quantity);
        Assert.Equal(4, moved.To.Collection.CopyCount);

        // Asking for more copies than are left moves what is there; the card then leaves the source.
        using var rest = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{binder.Id}/cards/{bolt.Id}/move", new MoveCardRequest(deck.Id, 9), ContractsJsonContext.Default.MoveCardRequest));
        var last = (await rest.Content.ReadFromJsonAsync(ContractsJsonContext.Default.MoveCardResult))!;
        Assert.Null(last.From.Card);
        Assert.Equal(0, last.From.Collection.CardCount);
        Assert.Equal(5, last.To.Card!.Quantity);

        var target = (await client.GetFromJsonAsync($"/api/collections/{deck.Id}", ContractsJsonContext.Default.CollectionDetail))!;
        var landed = Assert.Single(target.Cards);
        using var same = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{deck.Id}/cards/{landed.Id}/move", new MoveCardRequest(deck.Id, 1), ContractsJsonContext.Default.MoveCardRequest));
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        using var nowhere = await client.SendAsync(Json(HttpMethod.Post, $"/api/collections/{deck.Id}/cards/{landed.Id}/move", new MoveCardRequest(Guid.NewGuid(), 1), ContractsJsonContext.Default.MoveCardRequest));
        Assert.Equal(HttpStatusCode.NotFound, nowhere.StatusCode);
    }

    [Fact]
    public async Task FindCardsAcrossCollections()
    {
        using var client = await SignedInAsync();
        var binder = await CreateAsync(client, "Find binder");
        var deck = await CreateAsync(client, "Find deck", "deck");
        await ImportAsync(client, binder.Id, "2 Lightning Bolt\n1 Doom Blade\n");
        await ImportAsync(client, deck.Id, "3 Lightning Bolt\n");

        var found = (await client.GetFromJsonAsync("/api/collections/find?q=BOLT", ContractsJsonContext.Default.FindCardsResult))!;
        var bolt = Assert.Single(found.Cards, c => c.Name == "Lightning Bolt");
        Assert.True(bolt.Quantity >= 5);
        Assert.Contains(bolt.Places, p => p.CollectionId == binder.Id && p.Quantity == 2);
        Assert.Contains(bolt.Places, p => p.CollectionId == deck.Id && p.Quantity == 3 && p.Kind == "deck");
        Assert.DoesNotContain(found.Cards, c => c.Name == "Doom Blade");

        var tooShort = (await client.GetFromJsonAsync("/api/collections/find?q=b", ContractsJsonContext.Default.FindCardsResult))!;
        Assert.Empty(tooShort.Cards);
    }

    [Fact]
    public async Task AnalysisAddsUpTheChosenCollections()
    {
        using var client = await SignedInAsync();
        var binder = await CreateAsync(client, "Binder");
        var deck = await CreateAsync(client, "Bolts", "deck");
        await ImportAsync(client, binder.Id, "2 Lightning Bolt\n1 Doom Blade\n");
        await ImportAsync(client, deck.Id, "3 Lightning Bolt\n");

        using var response = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, "en", [binder.Id, deck.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Null(result.Error);
        Assert.Equal("collections", result.Parsed.ProviderId);
        Assert.Equal(2, result.Report.MatchedCards);
        Assert.Equal(6, result.Report.MatchedCopies);

        using var onlyDeck = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, "en", [deck.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        var deckOnly = (await onlyDeck.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Equal(3, deckOnly.Report.MatchedCopies);

        // An empty selection is reported like an empty paste.
        var empty = await CreateAsync(client, "Empty");
        using var none = await client.SendAsync(Json(HttpMethod.Post, "/api/decks/analyze",
            new AnalyzeRequest(null, null, "en", [empty.Id]), ContractsJsonContext.Default.AnalyzeRequest));
        var emptyResult = (await none.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse))!;
        Assert.Equal("empty", emptyResult.Error);
    }

    [Fact]
    public async Task CardSearchFindsNamesByWordAndInside()
    {
        using var client = _factory.CreateClient();
        var result = await client.GetFromJsonAsync("/api/cards/search?q=light&limit=5", ContractsJsonContext.Default.CardSearchResult);
        var bolt = Assert.Single(result!.Cards, c => c.Name == "Lightning Bolt");
        Assert.Equal("{R}", bolt.ManaCost);
        Assert.Equal("Instant", bolt.TypeLine);
        Assert.StartsWith("https://cards.scryfall.io/small/front/", bolt.Image);

        var byWord = await client.GetFromJsonAsync("/api/cards/search?q=bolt", ContractsJsonContext.Default.CardSearchResult);
        Assert.Contains(byWord!.Cards, c => c.Name == "Lightning Bolt");

        // The exact name comes first.
        var exact = await client.GetFromJsonAsync("/api/cards/search?q=lightning%20bolt", ContractsJsonContext.Default.CardSearchResult);
        Assert.Equal("Lightning Bolt", exact!.Cards[0].Name);

        // "ist" is inside Blood Artist, not at the start of a word.
        var inside = await client.GetFromJsonAsync("/api/cards/search?q=ist", ContractsJsonContext.Default.CardSearchResult);
        Assert.Contains(inside!.Cards, c => c.Name == "Blood Artist");

        var none = await client.GetFromJsonAsync("/api/cards/search?q=zzzz", ContractsJsonContext.Default.CardSearchResult);
        Assert.Empty(none!.Cards);
    }

    [Fact]
    public async Task CardSearchCanKeepToAFormatAndPagesTheRest()
    {
        using var client = _factory.CreateClient();
        var modern = await client.GetFromJsonAsync("/api/cards/search?q=lightning%20bolt&format=modern", ContractsJsonContext.Default.CardSearchResult);
        Assert.Contains(modern!.Cards, c => c.Name == "Lightning Bolt");

        // The fixture's Lightning Bolt is not Standard-legal.
        var standard = await client.GetFromJsonAsync("/api/cards/search?q=lightning%20bolt&format=standard", ContractsJsonContext.Default.CardSearchResult);
        Assert.DoesNotContain(standard!.Cards, c => c.Name == "Lightning Bolt");
        var plains = await client.GetFromJsonAsync("/api/cards/search?q=plains&format=standard", ContractsJsonContext.Default.CardSearchResult);
        Assert.Contains(plains!.Cards, c => c.Name == "Plains");

        // A page at a time, and the total says how many there are in all.
        var first = await client.GetFromJsonAsync("/api/cards/search?q=a&limit=2", ContractsJsonContext.Default.CardSearchResult);
        Assert.Equal(2, first!.Cards.Count);
        Assert.True(first.Total > 2, $"matches: {first.Total}");
        var second = await client.GetFromJsonAsync("/api/cards/search?q=a&limit=2&offset=2", ContractsJsonContext.Default.CardSearchResult);
        Assert.Equal(first.Total, second!.Total);
        Assert.Empty(second.Cards.Select(c => c.Name).Intersect(first.Cards.Select(c => c.Name)));
    }

    [Fact]
    public async Task CardSearchCanKeepToTheCardsTheUserOwns()
    {
        using var client = await SignedInAsync();
        var binder = await CreateAsync(client, "Owned search");
        await ImportAsync(client, binder.Id, "3 Lightning Bolt\n");
        var wishlist = await CreateAsync(client, "Owned search wishlist", "wishlist");
        await ImportAsync(client, wishlist.Id, "2 Wrath of God\n");

        var mine = await client.GetFromJsonAsync("/api/cards/search?q=light&owned=true", ContractsJsonContext.Default.CardSearchResult);
        var bolt = Assert.Single(mine!.Cards, c => c.Name == "Lightning Bolt");
        Assert.True(bolt.Owned >= 3, $"copies owned: {bolt.Owned}");

        // Basic lands are free: the search of one's own cards finds them too, with no copies to tell.
        var basics = await client.GetFromJsonAsync("/api/cards/search?q=plains&owned=true&format=standard", ContractsJsonContext.Default.CardSearchResult);
        Assert.Null(Assert.Single(basics!.Cards, c => c.Name == "Plains").Owned);

        // A wishlist holds cards the user wants, not cards they have.
        var wished = await client.GetFromJsonAsync("/api/cards/search?q=wrath&owned=true", ContractsJsonContext.Default.CardSearchResult);
        Assert.DoesNotContain(wished!.Cards, c => c.Name == "Wrath of God");
        var every = await client.GetFromJsonAsync("/api/cards/search?q=wrath", ContractsJsonContext.Default.CardSearchResult);
        Assert.Contains(every!.Cards, c => c.Name == "Wrath of God");
        Assert.All(every.Cards, c => Assert.Null(c.Owned));

        using var remote = _factory.FromAnotherMachine();
        using var anonymous = remote.CreateClient();
        using var refused = await anonymous.GetAsync("/api/cards/search?q=light&owned=true");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task CardImagesByNameRedirectToTheCdn()
    {
        using var client = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var bolt = await client.GetAsync("/api/cards/image?name=lightning%20bolt");
        Assert.Equal(HttpStatusCode.Redirect, bolt.StatusCode);
        Assert.StartsWith("https://cards.scryfall.io/normal/front/", bolt.Headers.Location!.ToString());
        using var unknown = await client.GetAsync("/api/cards/image?name=No%20Such%20Card");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task CardSearchNeedsEveryWordInTheNameTypeLineOrText()
    {
        using var client = _factory.CreateClient();
        async Task<List<string>> Search(string q) => (await client.GetFromJsonAsync($"/api/cards/search?q={Uri.EscapeDataString(q)}&limit=20", ContractsJsonContext.Default.CardSearchResult))!.Cards.Select(c => c.Name).ToList();

        // Words of the rules text, in any order, anywhere inside a word.
        Assert.Equal(["Viscera Seer"], await Search("scry sacrif"));
        // The type line counts: both Vampires, and not the other cards.
        var vampires = await Search("vampire");
        Assert.Contains("Viscera Seer", vampires);
        Assert.Contains("Blood Artist", vampires);
        Assert.DoesNotContain("Lightning Bolt", vampires);
        // One word from the name, one from the text: still a match; every word must match somewhere.
        Assert.Equal(["Blood Artist"], await Search("blood gain"));
        Assert.Empty(await Search("blood scry"));
        // Name matches come before text matches.
        var lightning = await Search("lightning");
        Assert.Equal("Lightning Bolt", lightning[0]);
    }
}
