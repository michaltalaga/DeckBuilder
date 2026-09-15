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
    public async Task AnalyzeReturnsTheReportTheRankingAndWordsReasonsInTheRequestedLanguage()
    {
        using var client = _factory.CreateClient();
        var text = "4 Lightning Bolt\n4 Viscera Seer\n4 Blood Artist\n2 Doom Blade\n1 Bonecrusher Giant\n1 Totally Unknown Card\n";
        using var message = Post("/api/decks/analyze", new AnalyzeRequest(text, null, null, "pl", null), ContractsJsonContext.Default.AnalyzeRequest);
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

        Assert.NotEmpty(result.Ranked);
        // Passing units first, then by score; the tiny fixture collection cannot satisfy any archetype's gate.
        Assert.All(result.Ranked, r => Assert.False(r.PassesGate));
        for (var i = 1; i < result.Ranked.Count; i++) Assert.True(result.Ranked[i - 1].Score >= result.Ranked[i].Score);
        var aristocrats = Assert.Single(result.Ranked, r => r.Id == "aristocrats-B");
        Assert.Equal("B", aristocrats.Colors);
        Assert.NotEmpty(aristocrats.Failures);
        Assert.All(aristocrats.Failures, f => Assert.StartsWith("potrzeba", f));
        Assert.InRange(aristocrats.Components.Engine, 0, 1);
        Assert.Empty(result.Decks);
    }

    [Fact]
    public async Task AnalyzeReportsParseErrorsInsteadOfFailing()
    {
        using var client = _factory.CreateClient();
        using var message = Post("/api/decks/analyze", new AnalyzeRequest("   ", null, null, "en", null), ContractsJsonContext.Default.AnalyzeRequest);
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Equal("empty", result.Error);
        Assert.Empty(result.Ranked);
    }

    [Fact]
    public async Task AnalyzeUnderstandsTheCompactArenaJson()
    {
        using var client = _factory.CreateClient();
        var text = "{\"source\":\"mtga-log\",\"snapshot\":false,\"snapshotCards\":0,\"decks\":1,\"pools\":0,\"deckNames\":[\"Burn\"],\"cards\":{\"70001\":4,\"70004\":1}}";
        using var message = Post("/api/decks/analyze", new AnalyzeRequest(text, null, null, "en", 0), ContractsJsonContext.Default.AnalyzeRequest);
        using var response = await client.SendAsync(message);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Null(result.Error);
        Assert.Equal("arena", result.Parsed.ProviderId);
        Assert.NotNull(result.Parsed.Arena);
        Assert.Equal(new[] { "Burn" }, result.Parsed.Arena.DeckNames);
        Assert.Equal(1, result.Report.MatchedCards);
        Assert.Equal("Arena #70004", Assert.Single(result.Report.Unmatched).Name);
    }

    [Fact]
    public async Task BuildRejectsUnknownAndUnbuildableDecks()
    {
        using var client = _factory.CreateClient();
        using var unknown = Post("/api/decks/build", new BuildRequest("4 Lightning Bolt", null, null, "en", "no-such-unit"), ContractsJsonContext.Default.BuildRequest);
        using var notFound = await client.SendAsync(unknown);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);

        using var unbuildable = Post("/api/decks/build", new BuildRequest("4 Lightning Bolt", null, null, "en", "aristocrats-B"), ContractsJsonContext.Default.BuildRequest);
        using var gated = await client.SendAsync(unbuildable);
        Assert.Equal(HttpStatusCode.NotFound, gated.StatusCode);
    }

    [Fact]
    public async Task ArenaParseStreamsLogFilesAndReturnsTheCompactJson()
    {
        using var client = _factory.CreateClient();
        var log = "[UnityCrossThreadLogger]==> DeckUpsertDeckV3 {\"id\":\"1\",\"request\":\"{\\\"Summary\\\":{\\\"DeckId\\\":\\\"0f1e2d3c-4b5a-6978-8a9b-0c1d2e3f4a5b\\\",\\\"Name\\\":\\\"Burn\\\"},\\\"Deck\\\":{\\\"MainDeck\\\":[{\\\"cardId\\\":70001,\\\"quantity\\\":4},{\\\"cardId\\\":70005,\\\"quantity\\\":2}],\\\"Sideboard\\\":[]}}\"}\n";
        using var content = new MultipartFormDataContent { { new StringContent(log), "files", "Player.log" } };
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/arena/parse") { Content = content };
        message.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var parsed = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ArenaParseResponse);
        Assert.NotNull(parsed);
        Assert.Equal(2, parsed.Cards);
        Assert.Equal(1, parsed.Info.Decks);
        Assert.Equal(new[] { "Burn" }, parsed.Info.DeckNames);
        Assert.Contains("\"source\":\"mtga-log\"", parsed.Text);

        // The compact JSON round-trips through the analysis as an Arena import.
        using var analyze = Post("/api/decks/analyze", new AnalyzeRequest(parsed.Text, "arena", null, "en", 0), ContractsJsonContext.Default.AnalyzeRequest);
        using var analyzed = await client.SendAsync(analyze);
        var result = await analyzed.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Equal(2, result.Report.MatchedCards);
    }

    [Fact]
    public async Task AnalyzeRequiresTheXhrHeader()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/decks/analyze", new AnalyzeRequest("4 Lightning Bolt", null, null, null, null), ContractsJsonContext.Default.AnalyzeRequest);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
