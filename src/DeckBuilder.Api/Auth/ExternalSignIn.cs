using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.OAuth;

namespace DeckBuilder.Api.Auth;

/// <summary>Configured external providers (only those with credentials are offered).</summary>
public sealed record GoogleCredentials(string ClientId, string ClientSecret);

public sealed class ExternalProviders
{
    public const string GoogleName = "google";

    public GoogleCredentials? Google { get; init; }

    public IReadOnlyList<string> Enabled => Google is null ? [] : [GoogleName];

    public bool IsEnabled(string provider) => Enabled.Contains(provider, StringComparer.OrdinalIgnoreCase);

    public static ExternalProviders FromConfiguration(IConfiguration configuration)
    {
        var google = configuration.GetSection("Authentication:Google");
        var clientId = google["ClientId"];
        var clientSecret = google["ClientSecret"];
        return new ExternalProviders
        {
            Google = string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret) ? null : new GoogleCredentials(clientId, clientSecret),
        };
    }
}

/// <summary>Claims of the application cookie.</summary>
public static class AppClaims
{
    public const string Provider = "provider";
    public const string Picture = "picture";
}

public static class ExternalSignIn
{
    /// <summary>Replaces the provider's identity with the application's identity (our user id) after upserting the account.</summary>
    public static async Task OnCreatingTicketAsync(OAuthCreatingTicketContext context)
    {
        var external = context.Principal?.Identity as ClaimsIdentity
                       ?? throw new InvalidOperationException("The external provider returned no identity.");
        var providerKey = external.FindFirst(ClaimTypes.NameIdentifier)?.Value
                          ?? throw new InvalidOperationException("The external provider returned no subject id.");
        var email = external.FindFirst(ClaimTypes.Email)?.Value;
        var name = external.FindFirst(ClaimTypes.Name)?.Value;
        var picture = external.FindFirst("urn:google:picture")?.Value
                      ?? external.FindFirst("urn:google:image")?.Value
                      ?? external.FindFirst(AppClaims.Picture)?.Value;

        var users = context.HttpContext.RequestServices.GetRequiredService<UserService>();
        var user = await users.UpsertExternalLoginAsync(ExternalProviders.GoogleName, providerKey, email, name, picture, context.HttpContext.RequestAborted);

        context.Principal = new ClaimsPrincipal(BuildIdentity(user.Id, user.DisplayName, user.Email, user.AvatarUrl, ExternalProviders.GoogleName, context.Scheme.Name));
    }

    public static ClaimsIdentity BuildIdentity(Guid userId, string displayName, string? email, string? avatarUrl, string provider, string authenticationType)
    {
        var identity = new ClaimsIdentity(authenticationType, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, displayName));
        if (!string.IsNullOrEmpty(email)) identity.AddClaim(new Claim(ClaimTypes.Email, email));
        if (!string.IsNullOrEmpty(avatarUrl)) identity.AddClaim(new Claim(AppClaims.Picture, avatarUrl));
        identity.AddClaim(new Claim(AppClaims.Provider, provider));
        return identity;
    }
}
