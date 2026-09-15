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

// Card index in memory for lookups (the engine runs in the browser over the user's own cards).
builder.Services.AddSingleton<IndexHost>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IndexHost>());
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ContractsJsonContext.Default));

// Authentication: cookie session, external providers configured in appsettings / user secrets.
var providers = ExternalProviders.FromConfiguration(builder.Configuration);
builder.Services.AddSingleton(providers);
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
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled")) app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();

app.UseResponseCompression();

// Framework files carry a content hash in their name (MudBlazor.z4j5evj81o.wasm), so they can be cached
// forever even in Development; a rebuild produces new names. Only dotnet.js and blazor.webassembly.js
// keep the default no-cache, because they embed the boot manifest that changes with every build.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    if (path.StartsWith("/_framework/", StringComparison.OrdinalIgnoreCase) && FingerprintedAsset.IsMatch(path))
    {
        context.Response.OnStarting(() =>
        {
            if (context.Response.StatusCode == StatusCodes.Status200OK)
                context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Task.CompletedTask;
        });
    }
    await next();
});
app.UseBlazorFrameworkFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = context =>
    {
        // Versioned card index files never change; manifest.json must always be revalidated.
        var path = context.Context.Request.Path.Value ?? "";
        if (path.StartsWith("/data/", StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl = path.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase)
                ? "no-cache"
                : "public, max-age=31536000, immutable";
        }
    },
});

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapCardEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

/// <summary>Exposed for integration tests.</summary>
public partial class Program;

internal static partial class FingerprintedAsset
{
    private static readonly System.Text.RegularExpressions.Regex Pattern = new(@"\.[a-z0-9]{10}\.(wasm|js|dat|blat|pdb|json|webcil)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static bool IsMatch(string path) => Pattern.IsMatch(path);
}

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
