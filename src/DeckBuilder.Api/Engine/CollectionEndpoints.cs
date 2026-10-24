using System.Security.Claims;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Api.Engine;

/// <summary>
/// Collections of a signed-in user, or of the local account on a server without sign-in, plus the card name search used when adding
/// cards by hand.
/// </summary>
public static class CollectionEndpoints
{
    public const int MaxNameLength = 100;
    public const int MaxCardNameLength = 200;
    /// <summary>Hits per search request; the client asks for the next page with an offset.</summary>
    public const int MaxSearchResults = 100;

    public static IEndpointRouteBuilder MapCollectionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/collections").RequireAuthorization().AddEndpointFilter<RequireXhrHeaderFilter>();

        group.MapGet("", async (ClaimsPrincipal user, CollectionsService service, CancellationToken ct)
            => Results.Json(await service.ListAsync(UserId(user), ct), ContractsJsonContext.Default.IReadOnlyListCollectionSummary));

        group.MapPost("", async (SaveCollectionRequest request, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            if (Validate(request) is { } invalid) return invalid;
            var userId = UserId(user);
            if (!await service.UserExistsAsync(userId, ct)) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in again.");
            if (await service.CountAsync(userId, ct) >= CollectionsService.MaxCollectionsPerUser)
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: $"At most {CollectionsService.MaxCollectionsPerUser} collections per account.");
            var created = await service.CreateAsync(userId, request.Name.Trim(), Kind(request.Kind), ct);
            return Results.Json(created, ContractsJsonContext.Default.CollectionSummary, statusCode: StatusCodes.Status201Created);
        });

        // Which collections hold cards whose name contains the query ("where are my Lightning Bolts?").
        group.MapGet("/find", async (string? q, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            var query = (q ?? "").Trim();
            if (query.Length > MaxCardNameLength) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "q is too long.");
            IReadOnlyList<OwnedCardDto> cards = query.Length < 2 ? [] : await service.FindCardsAsync(UserId(user), query, ct);
            return Results.Json(new FindCardsResult(cards), ContractsJsonContext.Default.FindCardsResult);
        });

        group.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            var detail = await service.GetAsync(UserId(user), id, ct);
            return detail is null ? Results.NotFound() : Results.Json(detail, ContractsJsonContext.Default.CollectionDetail);
        });

        group.MapPut("/{id:guid}", async (Guid id, SaveCollectionRequest request, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            if (Validate(request) is { } invalid) return invalid;
            var summary = await service.UpdateAsync(UserId(user), id, request.Name.Trim(), Kind(request.Kind), ct);
            return summary is null ? Results.NotFound() : Results.Json(summary, ContractsJsonContext.Default.CollectionSummary);
        });

        group.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, CollectionsService service, CancellationToken ct)
            => await service.DeleteAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound());

        // Import an export, a pasted list or the compact Arena JSON; unmatched rows come back in the report and are not stored.
        group.MapPost("/{id:guid}/import", async (Guid id, ImportRequest request, ClaimsPrincipal user, CollectionsService service, IndexHost host, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (request.Text is null) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "text is required.");
            if (request.Text.Length > AnalyzeEndpoints.MaxTextChars) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {AnalyzeEndpoints.MaxTextChars} characters per request.");
            var parsed = ProviderDetector.Parse(request.Text, AnalyzeEndpoints.CleanProvider(request.Provider));
            if (parsed.Error is not null) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: parsed.Error);
            var mode = string.Equals(request.Mode, "merge", StringComparison.OrdinalIgnoreCase) ? ImportMode.Merge : ImportMode.Replace;
            var result = await service.ImportAsync(UserId(user), id, parsed, mode, ct);
            return result is null ? Results.NotFound() : Results.Json(result, ContractsJsonContext.Default.ImportResult);
        });

        // Cards by hand: add copies by name, set or remove copies of a card, move copies to another collection.
        group.MapPost("/{id:guid}/cards", async (Guid id, AddCardRequest request, ClaimsPrincipal user, CollectionsService service, IndexHost host, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > MaxCardNameLength) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "name is required.");
            return Outcome(await service.AddCardAsync(UserId(user), id, request.Name.Trim(), Math.Clamp(request.Quantity, 1, CollectionsService.MaxCopies), ct));
        });

        group.MapPut("/{id:guid}/cards/{cardId:int}", async (Guid id, int cardId, SetQuantityRequest request, ClaimsPrincipal user, CollectionsService service, CancellationToken ct)
            => Outcome(await service.SetQuantityAsync(UserId(user), id, cardId, Math.Clamp(request.Quantity, 0, CollectionsService.MaxCopies), ct)));

        group.MapDelete("/{id:guid}/cards/{cardId:int}", async (Guid id, int cardId, ClaimsPrincipal user, CollectionsService service, CancellationToken ct)
            => Outcome(await service.SetQuantityAsync(UserId(user), id, cardId, 0, ct)));

        group.MapPost("/{id:guid}/cards/{cardId:int}/move", async (Guid id, int cardId, MoveCardRequest request, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            if (request.TargetId == id) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Pick another collection to move the cards to.");
            var result = await service.MoveCardAsync(UserId(user), id, cardId, request.TargetId, Math.Clamp(request.Quantity, 1, CollectionsService.MaxCopies), ct);
            return result is null ? Results.NotFound() : Results.Json(result, ContractsJsonContext.Default.MoveCardResult);
        });

        // Cards of the index by name, type line and rules text, for the add-by-hand searches. Public: the index is public data.
        // owned=true searches only the signed-in user's own cards and says how many copies they have of each; basic lands are free, so
        // it finds them too.
        app.MapGet("/api/cards/search", async (string? q, int? limit, int? offset, bool? owned, string? format, ClaimsPrincipal user, CollectionsService collections, IndexHost host, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            Dictionary<string, int>? mine = null;
            if (owned == true)
            {
                var userId = UserId(user);
                if (userId == Guid.Empty) return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Sign in to search your own cards.");
                mine = await collections.OwnedCopiesAsync(userId, ct);
            }
            // Only the player's own cards, only the ones a format allows, or both.
            var legal = AnalyzeEndpoints.ParseFormat(format);
            Func<Card, bool>? keep = null;
            if (mine is not null && legal is { } both) keep = c => (c.IsBasicLand || mine.ContainsKey(c.Name)) && c.IsLegal(both);
            else if (mine is not null) keep = c => c.IsBasicLand || mine.ContainsKey(c.Name);
            else if (legal is { } only) keep = c => c.IsLegal(only);
            var page = await host.SearchCardsAsync(q ?? "", Math.Clamp(limit ?? 10, 1, MaxSearchResults), Math.Max(0, offset ?? 0), keep);
            var cards = page.Cards
                .Select(c => new CardHitDto(c.Name, c.ManaCostText, c.TypeLine, CardImages.UrlFor(c.CanonicalPrintingId), mine is not null && mine.TryGetValue(c.Name, out var n) ? n : null))
                .ToList();
            return Results.Json(new CardSearchResult(cards, page.Total), ContractsJsonContext.Default.CardSearchResult);
        });

        // A card's image by name, for previews of names in text: a redirect to its canonical printing on Scryfall's CDN.
        app.MapGet("/api/cards/image", (string? name, bool? back, IndexHost host, HttpContext context) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var card = host.FindCard(name ?? "") ?? host.Index!.FindByName(DeckBuilder.Core.Matching.NameKey.Normalize(name)).FirstOrDefault();
            var url = card is null ? null : CardImages.UrlFor(card.CanonicalPrintingId, "normal", back == true && card.HasBackFace);
            if (url is null) return Results.NotFound();
            context.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.Redirect(url);
        });

        return app;
    }

    public static Guid UserId(ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    private static IResult? Validate(SaveCollectionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > MaxNameLength)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"name is required (at most {MaxNameLength} characters).");
        if (request.Kind is not null && !CollectionKinds.IsValid(request.Kind))
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "kind must be one of: " + string.Join(", ", CollectionKinds.All));
        return null;
    }

    private static string Kind(string? kind) => kind ?? CollectionKinds.Binder;

    private static IResult Outcome(CardChangeOutcome outcome) => outcome.Status switch
    {
        CardChangeStatus.NotFound => Results.NotFound(),
        CardChangeStatus.UnknownCard => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "unknown-card"),
        _ => Results.Json(outcome.Result!, ContractsJsonContext.Default.CardChangeResult),
    };
}
