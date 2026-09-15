using System.Security.Claims;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;

namespace DeckBuilder.Api.Engine;

/// <summary>Collections of a signed-in user, plus the card name search used when adding cards by hand.</summary>
public static class CollectionEndpoints
{
    public const int MaxNameLength = 100;
    public const int MaxSearchResults = 25;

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
            return Results.Json(created, ContractsJsonContext.Default.CollectionDetail, statusCode: StatusCodes.Status201Created);
        });

        group.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            var detail = await service.GetAsync(UserId(user), id, ct);
            return detail is null ? Results.NotFound() : Results.Json(detail, ContractsJsonContext.Default.CollectionDetail);
        });

        group.MapPut("/{id:guid}", async (Guid id, SaveCollectionRequest request, ClaimsPrincipal user, CollectionsService service, CancellationToken ct) =>
        {
            if (Validate(request) is { } invalid) return invalid;
            var detail = await service.UpdateAsync(UserId(user), id, request.Name.Trim(), Kind(request.Kind), ct);
            return detail is null ? Results.NotFound() : Results.Json(detail, ContractsJsonContext.Default.CollectionDetail);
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

        group.MapPut("/{id:guid}/cards", async (Guid id, SetCardRequest request, ClaimsPrincipal user, CollectionsService service, IndexHost host, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "name is required.");
            var outcome = await service.SetCardAsync(UserId(user), id, request.Name.Trim(), Math.Clamp(request.Quantity, 0, 9999), ct);
            if (!outcome.CollectionFound) return Results.NotFound();
            if (!outcome.CardKnown) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "unknown-card");
            return outcome.Card is null ? Results.NoContent() : Results.Json(outcome.Card, ContractsJsonContext.Default.CollectionCardDto);
        });

        group.MapDelete("/{id:guid}/cards/{cardId:int}", async (Guid id, int cardId, ClaimsPrincipal user, CollectionsService service, CancellationToken ct)
            => await service.RemoveCardAsync(UserId(user), id, cardId, ct) ? Results.NoContent() : Results.NotFound());

        // Card names starting with the query, for the add-by-hand box. Public: the index is public data.
        app.MapGet("/api/cards/search", (string? q, int? limit, IndexHost host) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var names = host.SearchNames(q ?? "", Math.Clamp(limit ?? 10, 1, MaxSearchResults));
            return Results.Json(new CardSearchResult(names), ContractsJsonContext.Default.CardSearchResult);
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
}
