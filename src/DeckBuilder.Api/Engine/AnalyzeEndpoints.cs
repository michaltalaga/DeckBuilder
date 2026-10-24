using System.Security.Claims;
using DeckBuilder.Api.Auth;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Api.Engine;

/// <summary>
/// The cards a request names: collection text, or the stored collections of the signed-in user, matched against the card index. Decks
/// are built from the same source.
/// </summary>
public static class AnalyzeEndpoints
{
    public const int MaxTextChars = 2_000_000;

    public static IEndpointRouteBuilder MapAnalyzeEndpoints(this IEndpointRouteBuilder app)
    {
        // What the cards of the source matched; the app keeps the source and builds decks from it.
        app.MapPost("/api/decks/analyze", async (AnalyzeRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (parsed, error) = await SourceAsync(request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (error is not null || parsed is null) return error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var lang = DeckMapper.ParseLang(request.Lang);
            var version = host.Manifest!.Version;
            if (parsed.Error is not null)
                return Results.Json(DeckMapper.Failed(version, lang, parsed), ContractsJsonContext.Default.AnalyzeResponse);
            return Results.Json(DeckMapper.ToResponse(version, lang, parsed, Match(host, parsed)), ContractsJsonContext.Default.AnalyzeResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // Every card of the source with the copies the player has, by name: the deck page's search shows them next to any card, counted
        // as the deck's own rows count them. A source that holds no cards owns none.
        app.MapPost("/api/decks/owned", async (AnalyzeRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (parsed, error) = await SourceAsync(request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (error is not null || parsed is null) return error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var owned = parsed.Error is null ? Match(host, parsed).Cards : [];
            var cards = owned
                .GroupBy(o => o.Card.Name, StringComparer.Ordinal)
                .Select(g => new DeckCardDto(g.Key, g.Sum(o => o.Quantity)))
                .OrderBy(c => c.Name, StringComparer.Ordinal)
                .ToList();
            return Results.Json(cards, ContractsJsonContext.Default.IReadOnlyListDeckCardDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }

    /// <summary>Collection text, or the added-up cards of the signed-in user's stored collections.</summary>
    internal static async Task<(ParsedCollection? Parsed, IResult? Error)> SourceAsync(
        string? text, string? provider, IReadOnlyList<Guid>? collectionIds, ClaimsPrincipal user, CollectionsService collections, CancellationToken ct)
    {
        if (collectionIds is { Count: > 0 })
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return (null, Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to analyse stored collections."));
            var rows = await collections.RowsAsync(userId, collectionIds, ct);
            var parsed = new ParsedCollection
            {
                ProviderId = CollectionsService.CollectionsProviderId,
                ProviderName = CollectionsService.CollectionsProviderId,
                Rows = rows,
                Error = rows.Count == 0 ? "empty" : null,
            };
            return (parsed, null);
        }
        if (text is null) return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "text or collectionIds is required."));
        if (text.Length > MaxTextChars) return (null, Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxTextChars} characters per request."));
        return (ProviderDetector.Parse(text, CleanProvider(provider)), null);
    }

    internal static Collection Match(IndexHost host, ParsedCollection parsed)
        => new CollectionMatcher(host.Index!, host.Sets, host.ArenaIds).Match(parsed.Rows);

    internal static Format? ParseFormat(string? key) => Formats.TryParse(key, out var f) ? f : null;

    public static string? CleanProvider(string? provider)
        => string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "auto", StringComparison.OrdinalIgnoreCase) ? null : provider.Trim();
}
