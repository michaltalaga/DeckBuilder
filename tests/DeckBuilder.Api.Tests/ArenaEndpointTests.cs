using System.Net;
using System.Net.Http.Json;
using DeckBuilder.Api.Engine;
using DeckBuilder.ArenaReader;
using DeckBuilder.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DeckBuilder.Api.Tests;

public class ArenaEndpointTests : IClassFixture<IndexedApiFactory>
{
    private readonly IndexedApiFactory _factory;

    public ArenaEndpointTests(IndexedApiFactory factory)
    {
        _factory = factory;
    }

    private sealed class FakeArena(ArenaReadResult result) : IArenaCollectionSource
    {
        public ArenaReadResult Read() => result;
    }

    /// <summary>Requests appear to come from another machine.</summary>
    private sealed class RemoteClient : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.7");
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private WebApplicationFactory<Program> WithArena(ArenaReadResult result, bool remote = false)
        => _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IArenaCollectionSource>(new FakeArena(result));
            if (remote) services.AddSingleton<IStartupFilter>(new RemoteClient());
        }));

    private static ArenaReadResult Cards(params (int Id, int Copies)[] cards)
        => new(ArenaReadStatus.Ok, cards.ToDictionary(c => c.Id, c => c.Copies));

    /// <summary>70001 and 70005 are Arena ids of the fixture index; 99999 is a printing it has no id for; Oracle of the Alpha is digital-only.</summary>
    private static ArenaReadResult NamedCards() => Cards((70001, 3), (70005, 2), (70004, 1), (99999, 1)) with
    {
        Names = new Dictionary<int, string> { [70001] = "Lightning Bolt", [70004] = "Oracle of the Alpha", [99999] = "Doom Blade" },
    };

    private static HttpClient Client(WebApplicationFactory<Program> factory, bool signedIn = false)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        if (signedIn) client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        return client;
    }

    [Fact]
    public async Task ReadsTheRunningArenaAsJsonTheAnalysisUnderstands()
    {
        using var factory = WithArena(NamedCards());
        using var client = Client(factory);
        var arena = await client.GetFromJsonAsync("/api/arena/collection", ContractsJsonContext.Default.ArenaCollectionResponse);
        Assert.NotNull(arena);
        Assert.Equal((4, 7), (arena.Cards, arena.Copies));
        // Only the names matching needs: those of cards the index has no Arena id for.
        Assert.Contains("\"names\":{\"70004\":\"Oracle of the Alpha\",\"99999\":\"Doom Blade\"}", arena.Text);

        using var response = await client.PostAsJsonAsync("/api/decks/analyze", new AnalyzeRequest(arena.Text, null, null, "en", 0), ContractsJsonContext.Default.AnalyzeRequest);
        var result = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.AnalyzeResponse);
        Assert.NotNull(result);
        Assert.Equal("arena", result.Parsed.ProviderId);
        Assert.Equal((3, 6), (result.Report.MatchedCards, result.Report.MatchedCopies));
        Assert.Equal("Oracle of the Alpha", Assert.Single(result.Report.Unmatched).Name);
    }

    [Theory]
    [InlineData(ArenaReadStatus.NotRunning, "arena-not-running")]
    [InlineData(ArenaReadStatus.NotReady, "arena-not-ready")]
    [InlineData(ArenaReadStatus.NotSupported, "arena-unsupported")]
    [InlineData(ArenaReadStatus.Unreadable, "arena-unreadable")]
    public async Task SaysWhyArenaCouldNotBeRead(ArenaReadStatus status, string code)
    {
        using var factory = WithArena(ArenaReadResult.Failed(status, "detail"));
        using var client = Client(factory);
        using var response = await client.GetAsync("/api/arena/collection");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Title);
    }

    [Fact]
    public async Task SyncReplacesTheCardsOfACollection()
    {
        await _factory.EnsureTestUserAsync();
        using var factory = WithArena(NamedCards());
        using var client = Client(factory, signedIn: true);
        using var created = await client.PostAsJsonAsync("/api/collections", new SaveCollectionRequest("Arena", "other"), ContractsJsonContext.Default.SaveCollectionRequest);
        var collection = (await created.Content.ReadFromJsonAsync(ContractsJsonContext.Default.CollectionSummary))!;
        using var imported = await client.PostAsJsonAsync($"/api/collections/{collection.Id}/import", new ImportRequest("4 Doom Blade", null, null), ContractsJsonContext.Default.ImportRequest);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);

        using var synced = await client.PostAsync($"/api/collections/{collection.Id}/arena", null);
        Assert.Equal(HttpStatusCode.OK, synced.StatusCode);
        var result = await synced.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ImportResult);
        Assert.NotNull(result);
        Assert.Equal("arena", result.Parsed.ProviderId);
        Assert.Equal("Oracle of the Alpha", Assert.Single(result.Report.Unmatched).Name);
        Assert.Equal(
            [("Bonecrusher Giant // Stomp", 2), ("Doom Blade", 1), ("Lightning Bolt", 3)],
            result.Collection.Cards.Select(c => (c.Name, c.Quantity)).OrderBy(c => c.Name));
    }

    [Fact]
    public async Task SyncNeedsASignedInUserAndNothingIsReadForAnotherMachine()
    {
        using var factory = WithArena(Cards((70001, 1)));
        using var anonymous = Client(factory);
        using var sync = await anonymous.PostAsync($"/api/collections/{Guid.NewGuid()}/arena", null);
        Assert.Equal(HttpStatusCode.Unauthorized, sync.StatusCode);

        using var remoteFactory = WithArena(Cards((70001, 1)), remote: true);
        using var remote = Client(remoteFactory);
        using var response = await remote.GetAsync("/api/arena/collection");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("arena-unsupported", (await response.Content.ReadFromJsonAsync<ProblemDetails>())?.Title);
    }
}
