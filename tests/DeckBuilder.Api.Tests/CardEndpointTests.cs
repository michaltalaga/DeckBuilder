using System.Net;
using System.Net.Http.Json;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.DataBuild.Build;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DeckBuilder.Api.Tests;

/// <summary>Builds a small index from the DataBuild fixtures once and serves it through the API.</summary>
public class IndexedApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "deckbuilder-api-index-" + Guid.NewGuid().ToString("N"));

    public string IndexDir => Path.Combine(_root, "index");

    /// <summary>Services a derived fixture replaces (a fake Claude).</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    public async Task InitializeAsync()
    {
        var fixtures = FindFixtures();
        await new IndexBuilder(new BuildOptions
        {
            OutDir = IndexDir,
            CacheDir = Path.Combine(_root, "cache"),
            LocalBulkFiles = new Dictionary<string, string>
            {
                ["default_cards"] = Path.Combine(fixtures, "mini-default-cards.jsonl"),
            },
            ScryfallUpdatedAt = "2026-09-15T00:00:00Z",
        }, TextWriter.Null).RunAsync(CancellationToken.None);
    }

    Task IAsyncLifetime.DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    /// <summary>The account behind <see cref="TestAuthHandler"/>; collections reference it, so it has to exist in the database.</summary>
    public async Task EnsureTestUserAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DeckBuilder.Api.Data.AppDbContext>();
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        if (await db.Users.FindAsync(id) is not null) return;
        var now = DateTime.UtcNow;
        db.Users.Add(new DeckBuilder.Api.Data.User { Id = id, Email = "tester@example.com", DisplayName = "Tester", CreatedAt = now, LastLoginAt = now });
        await db.SaveChangesAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={Path.Combine(_root, "app.db")}");
        builder.UseSetting("Index:Path", IndexDir);
        builder.UseSetting("Authentication:Google:ClientId", "");
        builder.UseSetting("Authentication:Google:ClientSecret", "");
        builder.ConfigureServices(services =>
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options => options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);
        });
        builder.ConfigureTestServices(ConfigureTestServices);
    }

    internal static string FindFixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "DeckBuilder.DataBuild.Tests", "Fixtures");
            if (File.Exists(Path.Combine(candidate, "mini-default-cards.jsonl"))) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("fixtures not found above " + AppContext.BaseDirectory);
    }
}

public class CardEndpointTests : IClassFixture<IndexedApiFactory>
{
    private readonly IndexedApiFactory _factory;

    public CardEndpointTests(IndexedApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task StatusReportsTheLoadedIndex()
    {
        using var client = _factory.CreateClient();
        var status = await client.GetFromJsonAsync("/api/status", ContractsJsonContext.Default.StatusDto);
        Assert.NotNull(status);
        Assert.True(status.IndexReady, status.IndexError);
        Assert.Equal(12, status.CardCount);
        Assert.NotEmpty(status.IndexVersion);
    }

    [Fact]
    public async Task ResolveReturnsOnlyTheOwnedCardsPlusBasics()
    {
        using var client = _factory.CreateClient();
        var request = new ResolveRequest(
        [
            new ResolveRow(2, "Lightning Bolt", 4, null, null, null, 0),
            new ResolveRow(3, "lightning bolt", 1, "m10", "146", null, 2),
            new ResolveRow(4, "Fire", 2, null, null, null, 0),
            new ResolveRow(5, "Doom Blad", 1, null, null, null, 0),
            new ResolveRow(6, "Totally Unknown Card", 1, null, null, null, 0),
            new ResolveRow(7, "Goblin", 3, "tm20", "8", null, 0),
        ]);
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/cards/resolve")
        {
            Content = JsonContent.Create(request, ContractsJsonContext.Default.ResolveRequest),
        };
        message.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resolved = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ResolveResponse);
        Assert.NotNull(resolved);

        // Plains (the only basic in the fixture) + Lightning Bolt + Fire // Ice + Doom Blade.
        Assert.Equal(4, resolved.Cards.Count);
        Assert.Equal(4, resolved.PrintingIds.Length);
        var index = CardIndex.Build(resolved.Cards, new IndexMeta { Version = resolved.IndexVersion });
        index.SetPrintingIds(resolved.PrintingIds);
        Assert.Single(index.Basics);

        var matched = resolved.Matched;
        Assert.Equal(4, matched.Count);
        var boltByName = matched.Single(m => m.Line == 2);
        var boltWithPrinting = matched.Single(m => m.Line == 3);
        Assert.Equal(boltByName.CardId, boltWithPrinting.CardId);
        // A set and collector number do not pick a printing: the row is matched by its name, and keeps what it said.
        Assert.Equal((int)MatchMethod.ExactName, boltByName.Method);
        Assert.Equal((int)MatchMethod.ExactName, boltWithPrinting.Method);
        Assert.Equal(("m10", "146"), (boltWithPrinting.Set, boltWithPrinting.Number));
        Assert.Equal("Lightning Bolt", index.Cards[boltByName.CardId].Name);
        Assert.Equal("aaaaaaaa-0000-0000-0000-000000000002", index.Cards[boltByName.CardId].CanonicalPrintingId);
        Assert.Equal("Fire // Ice", index.Cards[matched.Single(m => m.Line == 4).CardId].Name);

        var fuzzy = Assert.Single(resolved.Fuzzy);
        Assert.Equal("Doom Blade", index.Cards[fuzzy.CardId].Name);
        var unmatched = Assert.Single(resolved.Unmatched);
        Assert.Equal("Totally Unknown Card", unmatched.Name);
        var excluded = Assert.Single(resolved.Excluded);
        Assert.Equal("token", excluded.Reason);

        var collection = Collection.FromMatches(index,
            matched.Select(m => (m.CardId, new OwnedPrinting(m.Line, m.PrintingId, m.Set, m.Number, (Core.Csv.Finish)m.Finish, m.Quantity, (MatchMethod)m.Method))),
            new MatchReport { TotalRows = request.Rows.Count });
        Assert.Equal(3, collection.Cards.Count);
        Assert.Equal(5, collection.Cards.Single(c => c.Card.Name == "Lightning Bolt").Quantity);
    }

    [Fact]
    public async Task ResolveMatchesArenaCardIds()
    {
        using var client = _factory.CreateClient();
        var request = new ResolveRequest(
        [
            new ResolveRow(1, "", 4, null, null, null, 0, 70001),
            new ResolveRow(2, "", 2, null, null, null, 0, 70003),
            new ResolveRow(3, "", 1, null, null, null, 0, 70004),
        ]);
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/cards/resolve")
        {
            Content = JsonContent.Create(request, ContractsJsonContext.Default.ResolveRequest),
        };
        message.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var resolved = await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ResolveResponse);
        Assert.NotNull(resolved);

        // Plains + Lightning Bolt: 70001 is a paper printing, 70003 its Alchemy "A-" rebalance; both land on the paper card.
        Assert.Equal(2, resolved.Cards.Count);
        Assert.Equal(2, resolved.Matched.Count);
        Assert.All(resolved.Matched, m => Assert.Equal((int)MatchMethod.ArenaId, m.Method));
        Assert.Equal(resolved.Matched[0].CardId, resolved.Matched[1].CardId);
        // 70004 is an Alchemy-only card with no paper counterpart.
        var unmatched = Assert.Single(resolved.Unmatched);
        Assert.Equal("Arena #70004", unmatched.Name);
        Assert.Null(unmatched.Suggestion);
    }

    [Fact]
    public async Task ResolveRequiresTheXhrHeader()
    {
        using var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/cards/resolve", new ResolveRequest([]), ContractsJsonContext.Default.ResolveRequest);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

public class NoIndexTests
{
    [Fact]
    public async Task StatusExplainsAMissingIndex()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var status = await client.GetFromJsonAsync("/api/status", ContractsJsonContext.Default.StatusDto);
        Assert.NotNull(status);
        // The plain factory does not configure Index:Path; whether an index is found depends on the dev folders next to the repo.
        if (!status.IndexReady) Assert.Contains("data build", status.IndexError);
    }
}

/// <summary>A server that starts without an index builds one, here from the fixture cards instead of Scryfall's download.</summary>
public sealed class FirstStartBuildTests : IDisposable
{
    private readonly string _indexDir = Path.Combine(Path.GetTempPath(), "deckbuilder-first-start-" + Guid.NewGuid().ToString("N"));
    private readonly ApiFactory _factory = new();

    [Fact]
    public async Task BuildsTheIndexWhenThereIsNone()
    {
        using var factory = Server(Path.Combine(IndexedApiFactory.FindFixtures(), "mini-default-cards.jsonl"));
        using var client = factory.CreateClient();
        var status = await WaitAsync(client, s => s.IndexReady || s.Build?.Error is not null);
        Assert.True(status.IndexReady, status.Build?.Error ?? status.IndexError);
        Assert.Null(status.Build);
        Assert.True(status.CardCount > 0);
        Assert.True(File.Exists(Path.Combine(_indexDir, "manifest.json")));
        Assert.False(Directory.Exists(Path.Combine(_indexDir, "scryfall-cache")));
    }

    [Fact]
    public async Task AFailedBuildCanStartAgain()
    {
        using var factory = Server(Path.Combine(_indexDir, "missing.jsonl"));
        using var client = factory.CreateClient();
        var status = await WaitAsync(client, s => s.Build?.Error is not null);
        Assert.False(status.IndexReady);
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        using var again = await client.PostAsync("/api/index/build", null);
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
    }

    private WebApplicationFactory<Program> Server(string bulkFile) => _factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Index:Build", "true");
        builder.UseSetting("Index:Path", _indexDir);
        builder.UseSetting("Index:BulkFile", bulkFile);
    });

    private static async Task<StatusDto> WaitAsync(HttpClient client, Func<StatusDto, bool> done)
    {
        for (var i = 0; i < 300; i++)
        {
            var status = await client.GetFromJsonAsync("/api/status", ContractsJsonContext.Default.StatusDto);
            if (status is not null && done(status)) return status;
            await Task.Delay(100);
        }
        throw new TimeoutException("The index build did not finish.");
    }

    public void Dispose()
    {
        _factory.Dispose();
        try { Directory.Delete(_indexDir, recursive: true); } catch (IOException) { }
    }
}
