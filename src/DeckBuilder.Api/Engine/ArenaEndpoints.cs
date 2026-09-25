using System.Net;
using System.Security.Claims;
using DeckBuilder.Api.Auth;
using DeckBuilder.ArenaReader;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Arena;

namespace DeckBuilder.Api.Engine;

/// <summary>The collection of the MTG Arena client running on this machine.</summary>
public interface IArenaCollectionSource
{
    ArenaReadResult Read();
}

public sealed class ArenaCollectionSource : IArenaCollectionSource
{
    public ArenaReadResult Read() => ArenaCollectionReader.Read();
}

/// <summary>
/// Reads the collection of the MTG Arena client running on the machine the API runs on, for the quick import (the
/// compact JSON goes back and is analysed like pasted text) or straight into a stored collection, whose cards it
/// replaces. Only requests from this machine are answered: nobody else's game is on it.
/// </summary>
public static class ArenaEndpoints
{
    public static IEndpointRouteBuilder MapArenaEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/arena/collection", (HttpContext context, IArenaCollectionSource arena, IndexHost host, ILogger<IArenaCollectionSource> logger) =>
        {
            if (Read(context, arena, logger, out var read) is { } failed) return failed;
            // Names only for the cards the index cannot place by Arena id: matching needs nothing else.
            var names = read.Names.Where(n => !host.ArenaIds.TryResolve(n.Key, out _)).ToDictionary();
            var response = new ArenaCollectionResponse(ArenaCollection.ToJson(read.Cards, names), read.Cards.Count, read.Cards.Values.Sum());
            return Results.Json(response, ContractsJsonContext.Default.ArenaCollectionResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/collections/{id:guid}/arena", async (Guid id, HttpContext context, ClaimsPrincipal user, IArenaCollectionSource arena,
            ILogger<IArenaCollectionSource> logger, CollectionsService service, IndexHost host, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (Read(context, arena, logger, out var read) is { } failed) return failed;
            // The collection mirrors Arena, so a sync replaces its cards.
            var result = await service.ImportAsync(CollectionEndpoints.UserId(user), id, ArenaCollection.ToParsed(read.Cards, read.Names), ImportMode.Replace, ct);
            return result is null ? Results.NotFound() : Results.Json(result, ContractsJsonContext.Default.ImportResult);
        }).RequireAuthorization().AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }

    /// <summary>Null when the cards were read; otherwise the problem, titled with a code the web app puts into words.</summary>
    private static IResult? Read(HttpContext context, IArenaCollectionSource arena, ILogger logger, out ArenaReadResult read)
    {
        read = ArenaReadResult.Failed(ArenaReadStatus.NotSupported);
        if (!IsLocal(context)) return Problem("arena-unsupported");
        var result = arena.Read();
        if (result.Status == ArenaReadStatus.Ok)
        {
            read = result;
            return null;
        }
        logger.Log(result.Status == ArenaReadStatus.Unreadable ? LogLevel.Warning : LogLevel.Information,
            "MTG Arena collection not read: {Status} {Detail}", result.Status, result.Detail);
        return Problem(result.Status switch
        {
            ArenaReadStatus.NotRunning => "arena-not-running",
            ArenaReadStatus.NotReady => "arena-not-ready",
            ArenaReadStatus.NotSupported => "arena-unsupported",
            _ => "arena-unreadable",
        });
    }

    /// <summary>A request from this machine; the in-process test server has no remote address.</summary>
    private static bool IsLocal(HttpContext context)
        => context.Connection.RemoteIpAddress is not { } remote || IPAddress.IsLoopback(remote);

    private static IResult Problem(string code) => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: code);
}
