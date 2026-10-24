using DeckBuilder.Api.Ai;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using DeckBuilder.Api.Engine;
using DeckBuilder.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Machine-local settings (Google client id/secret, connection string) that stay out of git.
// Inserted right after appsettings.{Environment}.json so environment variables and command-line values still override it.
LocalSettings.Insert(builder.Configuration);

// Database: SQLite, code-first, migrations applied at startup.
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/deckbuilder.db";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<CollectionsService>();

// Card index in memory for lookups (the engine runs in the browser over the user's own cards).
builder.Services.AddSingleton<IndexHost>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IndexHost>());
// The language model (the Claude Code CLI on this machine or the Anthropic API) builds decks and writes guides, as jobs.
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.Section));
builder.Services.AddSingleton<DeckBuilder.Core.Llm.ILanguageModel, AiModel>();
builder.Services.AddSingleton<AiJobs>();
// The MTG Arena client on this machine, read on request.
builder.Services.AddSingleton<IArenaCollectionSource, ArenaCollectionSource>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ContractsJsonContext.Default));

// Authentication: cookie session, external providers configured in appsettings / user secrets. Without any, requests from
// this machine are the built-in local account.
var providers = ExternalProviders.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(providers);
var localAccount = LocalAccount.IsOn(builder.Configuration, providers);
var authentication = builder.Services
    .AddAuthentication(options => options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "deckbuilder.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        // An API never redirects to a login page; the client decides what to show.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
if (providers.Google is { } google)
{
    authentication.AddGoogle(options =>
    {
        options.ClientId = google.ClientId;
        options.ClientSecret = google.ClientSecret;
        options.CallbackPath = "/signin-google";
        options.SaveTokens = false;
        options.Events.OnCreatingTicket = ExternalSignIn.OnCreatingTicketAsync;
    });
}
builder.Services.AddAuthorization();

// Compress the app, the WebAssembly runtime and the card index on the fly (Brotli, then gzip).
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["application/wasm", "application/octet-stream", "application/manifest+json", "image/svg+xml"]);
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

if (builder.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

var app = builder.Build();

SqliteStorage.EnsureDirectory(connectionString);
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
    if (localAccount) await LocalAccount.EnsureUserAsync(db);
}

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();

app.UseResponseCompression();

// The web app is the Vite build copied into wwwroot: files under /assets/ carry a content hash and never
// change, everything else (index.html, the service worker, the manifest) is revalidated on every load.
var spaFiles = new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        var path = context.Context.Request.Path.Value ?? "";
        context.Context.Response.Headers.CacheControl = path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)
            ? "public, max-age=31536000, immutable"
            : "no-cache";
    },
};
app.UseStaticFiles(spaFiles);

app.UseAuthentication();
if (localAccount) app.UseLocalAccount();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapCardEndpoints();
app.MapAnalyzeEndpoints();
app.MapDeckToolsEndpoints();
app.MapCollectionEndpoints();
app.MapArenaEndpoints();
// Unknown API paths are 404s; every other unknown path is a client-side route of the web app.
app.MapFallback("/api/{**rest}", () => Results.NotFound());
app.MapFallback("/auth/{**rest}", () => Results.NotFound());
// Leftover Blazor paths (a stale debug proxy, an old service worker) get a 404, not the app shell.
app.MapFallback("/_framework/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html", spaFiles);

app.Run();

/// <summary>Exposed for integration tests.</summary>
public partial class Program;

internal static class LocalSettings
{
    public const string FileName = "appsettings.Local.json";

    public static void Insert(ConfigurationManager configuration)
    {
        var sources = configuration.Sources;
        var index = -1;
        for (var i = 0; i < sources.Count; i++)
        {
            if (sources[i] is Microsoft.Extensions.Configuration.Json.JsonConfigurationSource json
                && json.Path is { } path && path.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase))
                index = i;
        }
        var local = new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource { Path = FileName, Optional = true, ReloadOnChange = true };
        if (index < 0) sources.Add(local);
        else sources.Insert(index + 1, local);
    }
}
