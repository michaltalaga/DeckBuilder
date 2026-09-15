using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckBuilder.Web.Services;

public sealed record UserInfo(string Id, string Name, string? Email, string? AvatarUrl, string Provider);

public sealed record ProvidersResponse(IReadOnlyList<string> Providers);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(UserInfo))]
[JsonSerializable(typeof(ProvidersResponse))]
public partial class ApiJsonContext : JsonSerializerContext
{
}

/// <summary>Talks to the account endpoints of DeckBuilder.Api. When the site is served statically there is no API and sign-in stays hidden.</summary>
public sealed class AuthService
{
    private readonly HttpClient _http;
    private readonly AppState _state;

    public AuthService(HttpClient http, AppState state)
    {
        _http = http;
        _state = state;
    }

    public async Task RefreshAsync()
    {
        try
        {
            using var response = await _http.GetAsync("api/auth/providers");
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                SetUnavailable();
                return;
            }
            var providers = await response.Content.ReadFromJsonAsync(ApiJsonContext.Default.ProvidersResponse);
            _state.AuthProviders = providers?.Providers ?? [];
            _state.AuthAvailable = _state.AuthProviders.Count > 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            SetUnavailable();
            return;
        }

        try
        {
            using var me = await _http.GetAsync("api/me");
            _state.User = me.IsSuccessStatusCode ? await me.Content.ReadFromJsonAsync(ApiJsonContext.Default.UserInfo) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _state.User = null;
        }
        _state.Notify();
    }

    /// <summary>Server endpoint that starts the external sign-in; navigate with a full page load.</summary>
    public static string LoginUrl(string provider, string returnUrl)
        => $"auth/login/{provider}?returnUrl={Uri.EscapeDataString(returnUrl)}";

    public async Task LogoutAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "auth/logout");
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            using var response = await _http.SendAsync(request);
        }
        catch (HttpRequestException)
        {
            // Session cookie may already be gone; the client state is cleared either way.
        }
        _state.User = null;
        _state.Notify();
    }

    private void SetUnavailable()
    {
        _state.AuthAvailable = false;
        _state.AuthProviders = [];
        _state.User = null;
        _state.Notify();
    }
}
