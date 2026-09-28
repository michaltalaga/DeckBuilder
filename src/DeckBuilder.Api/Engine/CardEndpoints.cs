using DeckBuilder.Api.Auth;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;

namespace DeckBuilder.Api.Engine;

public static class CardEndpoints
{
    private const int MaxRows = 20000;

    public static IEndpointRouteBuilder MapCardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/status", (IndexHost host, ExternalProviders providers, DeckBuilder.Api.Ai.IClaude claude) => Results.Ok(new StatusDto(
            host.IsReady,
            host.Error,
            host.Manifest?.Version ?? "",
            host.Manifest?.ScryfallUpdatedAt ?? "",
            host.Index?.Cards.Length ?? 0,
            providers.Enabled,
            claude.Available)));

        // Tags, rules, archetypes and engine settings: small, cached by version.
        app.MapGet("/api/meta", (IndexHost host, HttpContext context) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            context.Response.Headers.CacheControl = "public, max-age=3600";
            context.Response.Headers.ETag = $"\"{host.Manifest!.Version}\"";
            return Results.Json(host.Index!.Meta, IndexJsonContext.Default.IndexMeta);
        });

        // The lookup: export rows in, the matching cards (as an index slice) and the match report out.
        app.MapPost("/api/cards/resolve", (ResolveRequest request, IndexHost host) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (request.Rows.Count > MaxRows) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxRows} rows per request.");

            var index = host.Index!;
            var rows = request.Rows.Select(r => new CollectionRow(r.Line, r.Name ?? "", r.Quantity, CollectionRow.Clean(r.Set)?.ToLowerInvariant(), CollectionRow.Clean(r.Number), CollectionRow.Clean(r.ScryfallId), (Finish)r.Finish, null, r.ArenaId is > 0 ? r.ArenaId : null)).ToList();
            host.Lookup!.Preload(rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
            var collection = new CollectionMatcher(index, host.Lookup, host.ArenaIds).Match(rows);

            var ids = new List<int>();
            var local = new Dictionary<int, int>();
            void Add(int id)
            {
                if (local.ContainsKey(id)) return;
                local[id] = ids.Count;
                ids.Add(id);
            }
            foreach (var basic in index.Basics.Values.OrderBy(c => c.Id)) Add(basic.Id);
            foreach (var owned in collection.Cards) Add(owned.Card.Id);

            var slice = host.Document!.Slice(ids);
            var printingIds = ids.Select(i => index.Cards[i].CanonicalPrintingId).ToArray();
            var matched = new List<MatchedRow>();
            foreach (var owned in collection.Cards)
            {
                foreach (var p in owned.Printings)
                    matched.Add(new MatchedRow(p.Line, local[owned.Card.Id], p.Quantity, (int)p.Method, p.ScryfallId, p.SetCode, p.CollectorNumber, (int)p.Finish));
            }
            var report = collection.Report;
            var response = new ResolveResponse(
                host.Manifest!.Version,
                slice,
                printingIds,
                matched,
                report.Fuzzy.Select(f => new FuzzyRow(f.Line, f.RawName, local[f.Card.Id], f.Distance)).ToList(),
                report.Unmatched.Select(u => new DeckBuilder.Contracts.UnmatchedRow(u.Line, u.Name, u.Quantity, u.Suggestion, u.Distance)).ToList(),
                report.Excluded.Select(e => new DeckBuilder.Contracts.ExcludedRow(e.Line, e.Name, e.Quantity, e.Reason)).ToList());
            return Results.Json(response, ContractsJsonContext.Default.ResolveResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }
}
