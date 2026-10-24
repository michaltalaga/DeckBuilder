using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeckBuilder.Api.Tests;

/// <summary>Boots the API against a throw-away SQLite file; optional fake Google credentials and a test sign-in scheme.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), "deckbuilder-api-" + Guid.NewGuid().ToString("N") + ".db");

    public bool WithGoogle { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        // Without an index the API would download Scryfall's card data and build one.
        builder.UseSetting("Index:Build", "false");
        builder.UseSetting("Authentication:Google:ClientId", WithGoogle ? "test-client-id" : "");
        builder.UseSetting("Authentication:Google:ClientSecret", WithGoogle ? "test-client-secret" : "");
        builder.ConfigureServices(services =>
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            // Authenticate requests with the test scheme (header-driven); sign-out still targets the cookie scheme explicitly.
            services.PostConfigure<AuthenticationOptions>(options => options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}

/// <summary>Signs in as a fixed user when the request carries the X-Test-User header.</summary>
public sealed class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Test";
    public const string Header = "X-Test-User";

    public TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(Header, out var name)) return Task.FromResult(AuthenticateResult.NoResult());
        var identity = ExternalSignIn.BuildIdentity(Guid.Parse("11111111-1111-1111-1111-111111111111"), name.ToString(), "tester@example.com", "https://example.com/a.png", "google", SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

public class AuthEndpointTests
{
    [Fact]
    public async Task MeIsEmptyWhenAnonymous()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task MeReturnsTheSignedInUser()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.Header, "Tester");
        var me = await client.GetFromJsonAsync<UserInfo>("/api/me");
        Assert.NotNull(me);
        Assert.Equal("11111111-1111-1111-1111-111111111111", me.Id);
        Assert.Equal("Tester", me.Name);
        Assert.Equal("tester@example.com", me.Email);
        Assert.Equal("https://example.com/a.png", me.AvatarUrl);
        Assert.Equal("google", me.Provider);
    }

    [Fact]
    public async Task ProvidersListsGoogleOnlyWhenConfigured()
    {
        using (var factory = new ApiFactory())
        using (var client = factory.CreateClient())
        {
            var providers = await client.GetFromJsonAsync<ProvidersResponse>("/api/auth/providers");
            Assert.NotNull(providers);
            Assert.Empty(providers.Providers);
            using var login = await client.GetAsync("/auth/login/google?returnUrl=/decks");
            Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        }

        using (var factory = new ApiFactory { WithGoogle = true })
        using (var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }))
        {
            var providers = await client.GetFromJsonAsync<ProvidersResponse>("/api/auth/providers");
            Assert.Equal(new[] { "google" }, providers!.Providers);
            using var login = await client.GetAsync("/auth/login/google?returnUrl=/decks");
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            Assert.StartsWith("https://accounts.google.com/", login.Headers.Location!.ToString());
        }
    }

    [Fact]
    public async Task LogoutRequiresTheXhrHeader()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var forbidden = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        request.Headers.Add(RequireXhrHeaderFilter.HeaderName, "XMLHttpRequest");
        using var ok = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
    }

    [Theory]
    [InlineData("/decks", true)]
    [InlineData("/", true)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://evil.example", false)]
    [InlineData("", false)]
    public void OnlyLocalReturnUrlsAreAccepted(string url, bool expected)
    {
        Assert.Equal(expected, AuthEndpoints.IsLocalUrl(url));
    }

    [Fact]
    public async Task ServesTheWebAppForClientRoutesButNotForUnknownApiPaths()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/decks/aristocrats-B");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Contains("<div id=\"root\">", await response.Content.ReadAsStringAsync());

        using var api = await client.GetAsync("/api/no-such-thing");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
    }
}

public class UserServiceTests
{
    private static AppDbContext CreateContext(string path)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options;
        var db = new AppDbContext(options);
        db.Database.Migrate();
        return db;
    }

    [Fact]
    public async Task UpsertCreatesThenUpdatesWithoutDuplicating()
    {
        var path = Path.Combine(Path.GetTempPath(), "deckbuilder-users-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await using (var db = CreateContext(path))
            {
                var service = new UserService(db);
                var first = await service.UpsertExternalLoginAsync("google", "sub-1", "a@example.com", "Ann", "https://img/1.png");
                var again = await service.UpsertExternalLoginAsync("google", "sub-1", "ann@example.com", "Ann B.", null);
                Assert.Equal(first.Id, again.Id);
                Assert.Equal("ann@example.com", again.Email);
                Assert.Equal("Ann B.", again.DisplayName);
                Assert.Equal("https://img/1.png", again.AvatarUrl);
                Assert.True(again.LastLoginAt >= first.CreatedAt);

                var other = await service.UpsertExternalLoginAsync("google", "sub-2", "b@example.com", null, null);
                Assert.NotEqual(first.Id, other.Id);
                Assert.Equal("b@example.com", other.DisplayName);
            }

            await using (var db = CreateContext(path))
            {
                Assert.Equal(2, await db.Users.CountAsync());
                Assert.Equal(2, await db.ExternalLogins.CountAsync());
                var user = await db.Users.Include(u => u.Logins).SingleAsync(u => u.Email == "ann@example.com");
                Assert.Single(user.Logins);
                Assert.Equal("sub-1", user.Logins[0].ProviderKey);
            }
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ProviderKeyMustBeUniquePerProvider()
    {
        var path = Path.Combine(Path.GetTempPath(), "deckbuilder-unique-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await using var db = CreateContext(path);
            db.Users.Add(new User { Id = Guid.NewGuid(), Email = "x@example.com", DisplayName = "X", Logins = { new ExternalLogin { Provider = "google", ProviderKey = "dup" } } });
            await db.SaveChangesAsync();
            db.Users.Add(new User { Id = Guid.NewGuid(), Email = "y@example.com", DisplayName = "Y", Logins = { new ExternalLogin { Provider = "google", ProviderKey = "dup" } } });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }
}
