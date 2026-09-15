using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;

namespace DeckBuilder.Api.Auth;

/// <summary>What the client learns about the signed-in user.</summary>
public sealed record UserInfo(string Id, string Name, string? Email, string? AvatarUrl, string Provider);

public sealed record ProvidersResponse(IReadOnlyList<string> Providers);

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/auth/providers", (ExternalProviders providers) => Results.Ok(new ProvidersResponse(providers.Enabled)));

        // Starts the external sign-in; the provider's callback signs the user in with the cookie scheme and redirects to returnUrl.
        app.MapGet("/auth/login/{provider}", (string provider, string? returnUrl, ExternalProviders providers) =>
        {
            if (!providers.IsEnabled(provider)) return Results.NotFound();
            var target = IsLocalUrl(returnUrl) ? returnUrl! : "/";
            var scheme = provider.ToLowerInvariant() switch
            {
                ExternalProviders.GoogleName => GoogleDefaults.AuthenticationScheme,
                _ => null,
            };
            return scheme is null ? Results.NotFound() : Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [scheme]);
        });

        app.MapPost("/auth/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapGet("/api/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true) return Results.Unauthorized();
            var info = new UserInfo(
                user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
                user.FindFirstValue(ClaimTypes.Name) ?? "",
                user.FindFirstValue(ClaimTypes.Email),
                user.FindFirstValue(AppClaims.Picture),
                user.FindFirstValue(AppClaims.Provider) ?? "");
            return Results.Ok(info);
        });

        return app;
    }

    /// <summary>Only same-site paths may be used as post-login redirects.</summary>
    public static bool IsLocalUrl(string? url)
        => !string.IsNullOrEmpty(url) && url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
}

/// <summary>Cross-site request forgery guard for cookie-authenticated mutations: browsers cannot add this header cross-origin without CORS consent.</summary>
public sealed class RequireXhrHeaderFilter : IEndpointFilter
{
    public const string HeaderName = "X-Requested-With";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
            && !string.Equals(request.Headers[HeaderName], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Missing X-Requested-With header.");
        }
        return await next(context);
    }
}
