using System.Net;
using System.Security.Claims;
using DeckBuilder.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DeckBuilder.Api.Auth;

/// <summary>
/// The account of a server without sign-in: when no sign-in provider is configured, requests from this machine act as one built-in
/// account, so collections, decks and the MTG Arena sync are kept on the server as for a signed-in user. Requests from other machines
/// stay anonymous: the rule the MTG Arena reader keeps too. <c>Authentication:LocalAccount=false</c> turns it off, for a server behind
/// a reverse proxy on its own machine, where every request looks local.
/// </summary>
public static class LocalAccount
{
    public const string Provider = "local";
    public const string Name = "Local account";

    public static readonly Guid UserId = new("00000000-0000-0000-0000-000000000001");

    public static bool IsOn(IConfiguration configuration, ExternalProviders providers)
        => providers.Enabled.Count == 0 && configuration.GetValue("Authentication:LocalAccount", true);

    /// <summary>A request from this machine; the in-process test server has no remote address.</summary>
    public static bool IsLocalRequest(HttpContext context)
        => context.Connection.RemoteIpAddress is not { } remote || IPAddress.IsLoopback(remote);

    /// <summary>The account's row: collections and decks belong to a user.</summary>
    public static async Task EnsureUserAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.Id == UserId, ct)) return;
        var now = DateTime.UtcNow;
        db.Users.Add(new User { Id = UserId, Email = "", DisplayName = Name, CreatedAt = now, LastLoginAt = now });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Requests from this machine that no sign-in authenticated become the local account.</summary>
    public static IApplicationBuilder UseLocalAccount(this IApplicationBuilder app)
        => app.Use((context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated != true && IsLocalRequest(context))
                context.User = new ClaimsPrincipal(ExternalSignIn.BuildIdentity(UserId, Name, null, null, Provider, "Local"));
            return next(context);
        });
}
