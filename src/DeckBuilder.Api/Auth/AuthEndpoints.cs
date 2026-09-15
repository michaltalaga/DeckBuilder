using System.Security.Claims;
using DeckBuilder.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;

namespace DeckBuilder.Api.Auth;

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

        // Landing page of the popup sign-in: tell the opener and close.
        app.MapGet("/auth/popup-done", () => Results.Content(PopupDoneHtml, "text/html; charset=utf-8"));

        app.MapPost("/auth/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // Anonymous is a normal state, not an error: 204 keeps the browser console clean on every page load.
        app.MapGet("/api/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true) return Results.NoContent();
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

    private const string PopupDoneHtml = """
        <!doctype html>
        <html><head><meta charset="utf-8"><title>Signed in</title></head>
        <body style="font-family:system-ui;text-align:center;padding:2rem">
        <p>Signed in. You can close this window.</p>
        <script>
          if (window.opener && !window.opener.closed) {
            // The message carries no data; any origin may receive it (the Vite dev server runs on another port).
            window.opener.postMessage({ type: 'deckbuilder-auth' }, '*');
            window.close();
          } else {
            window.location.replace('/');
          }
        </script>
        </body></html>
        """;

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
