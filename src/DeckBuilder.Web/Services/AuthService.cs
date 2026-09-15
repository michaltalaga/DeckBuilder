using System.Net.Http.Json;
using System.Text.Json;
using DeckBuilder.Contracts;

namespace DeckBuilder.Web.Services;

/// <summary>Account endpoints of DeckBuilder.Api. Sign-in runs in a popup so the app keeps its state.</summary>
public sealed class AuthService
{
    public const string PopupDonePath = "/auth/popup-done";

    private readonly HttpClient _http;
    private readonly AppState _state;
    private readonly BrowserServices _browser;

    public AuthService(HttpClient http, AppState state, BrowserServices browser)
    {
        _http = http;
        _state = state;
        _browser = browser;
    }

    /// <summary>Signs in through a popup; falls back to a full-page redirect when popups are blocked.</summary>
    public async Task SignInAsync(string provider, string returnUrl, Action<string> navigate)
    {
        var result = await _browser.OpenLoginPopupAsync(LoginUrl(provider, PopupDonePath));
        if (result == "blocked")
        {
            navigate(LoginUrl(provider, returnUrl));
            return;
        }
        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            using var me = await _http.GetAsync("api/me");
            _state.User = me.IsSuccessStatusCode ? await me.Content.ReadFromJsonAsync(ContractsJsonContext.Default.UserInfo) : null;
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
}
