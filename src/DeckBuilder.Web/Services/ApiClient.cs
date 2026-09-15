using System.Net.Http.Json;
using System.Text.Json;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Index;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace DeckBuilder.Web.Services;

/// <summary>Thin client of the DeckBuilder API: status, rules (meta) and the card lookup for a parsed collection.</summary>
public sealed class ApiClient
{
    private readonly HttpClient _http;

    public ApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<StatusDto?> GetStatusAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/status");
        request.SetBrowserRequestCache(BrowserRequestCache.NoCache);
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.StatusDto, ct);
    }

    public async Task<IndexMeta?> GetMetaAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("api/meta", ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.IndexMeta, ct);
    }

    /// <summary>Returns the resolved slice, or null with a message when the API refused (index missing, too many rows).</summary>
    public async Task<(ResolveResponse? Response, string? Error)> ResolveAsync(ResolveRequest request, CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/cards/resolve");
        message.Headers.Add("X-Requested-With", "XMLHttpRequest");
        message.Content = JsonContent.Create(request, ContractsJsonContext.Default.ResolveRequest);
        using var response = await _http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            return (null, $"{(int)response.StatusCode}: {Trim(text)}");
        }
        return (await response.Content.ReadFromJsonAsync(ContractsJsonContext.Default.ResolveResponse, ct), null);
    }

    private static string Trim(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("title", out var title)) return title.GetString() ?? text;
        }
        catch (JsonException)
        {
        }
        return text.Length > 200 ? text[..200] : text;
    }
}
