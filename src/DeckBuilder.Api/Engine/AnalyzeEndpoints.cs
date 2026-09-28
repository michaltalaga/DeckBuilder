using System.Security.Claims;
using DeckBuilder.Api.Auth;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Api.Engine;

/// <summary>
/// The engine behind the API: take the cards (collection text, or stored collections of the signed-in user),
/// match them, score every archetype and build the decks.
/// </summary>
public static class AnalyzeEndpoints
{
    public const int MaxTextChars = 2_000_000;
    public const int DefaultEager = 12;
    public const int MaxEager = 64;

    public static IEndpointRouteBuilder MapAnalyzeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/decks/analyze", async (AnalyzeRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (parsed, error) = await SourceAsync(request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (error is not null || parsed is null) return error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest);

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = ParseFormat(request.Format);
            var version = host.Manifest!.Version;
            if (parsed.Error is not null)
                return Results.Json(DeckMapper.Failed(version, lang, parsed), ContractsJsonContext.Default.AnalyzeResponse);

            var collection = Match(host, parsed);
            var engine = new DeckEngine(host.Index!);
            var eager = Math.Clamp(request.Eager ?? DefaultEager, 0, MaxEager);
            var result = engine.AnalyzeAll(collection, format, eager);
            return Results.Json(DeckMapper.ToResponse(version, lang, parsed, collection, result, host.Index!), ContractsJsonContext.Default.AnalyzeResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/build", async (BuildRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (string.IsNullOrEmpty(request.UnitId)) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "unitId is required.");
            var (parsed, error) = await SourceAsync(request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (error is not null || parsed is null) return error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            if (parsed.Error is not null) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: parsed.Error);

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = ParseFormat(request.Format);
            var engine = new DeckEngine(host.Index!);
            var unit = engine.Units.FirstOrDefault(u => string.Equals(u.Id, request.UnitId, StringComparison.Ordinal));
            if (unit is null) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown deck.");
            var collection = Match(host, parsed);
            var feasibility = engine.Score(unit, collection, format);
            if (!feasibility.PassesGate) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "This deck cannot be built from the collection.");
            var deck = engine.Build(feasibility, format);
            return Results.Json(DeckMapper.ToDeck(deck, host.Index!, lang), ContractsJsonContext.Default.DeckDto);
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
    {
        host.Lookup!.Preload(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
        return new CollectionMatcher(host.Index!, host.Lookup, host.ArenaIds).Match(parsed.Rows);
    }

    internal static Format? ParseFormat(string? key) => Formats.TryParse(key, out var f) ? f : null;

    public static string? CleanProvider(string? provider)
        => string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "auto", StringComparison.OrdinalIgnoreCase) ? null : provider.Trim();
}
