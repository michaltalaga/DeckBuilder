using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Machine-local settings (Google client id/secret, connection string) that stay out of git.
// Inserted right after appsettings.{Environment}.json so environment variables and command-line values still override it.
LocalSettings.Insert(builder.Configuration);

// Database: SQLite, code-first, migrations applied at startup.
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/deckbuilder.db";
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<UserService>();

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

app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapFallbackToFile("index.html");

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
