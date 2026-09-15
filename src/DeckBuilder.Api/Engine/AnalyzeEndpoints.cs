using System.Text;
using DeckBuilder.Api.Auth;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Arena;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace DeckBuilder.Api.Engine;

/// <summary>The engine behind the API: parse the collection text, match it, score every archetype and build the decks.</summary>
public static class AnalyzeEndpoints
{
    public const int MaxTextChars = 2_000_000;
    public const int DefaultEager = 12;
    public const int MaxEager = 64;
    public const int MaxArenaFiles = 10;
    public const long MaxArenaUploadBytes = 1L << 30;

    public static IEndpointRouteBuilder MapAnalyzeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/decks/analyze", (AnalyzeRequest request, IndexHost host) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (request.Text is null) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "text is required.");
            if (request.Text.Length > MaxTextChars) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxTextChars} characters per request.");

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = ParseFormat(request.Format);
            var version = host.Manifest!.Version;
            var parsed = ProviderDetector.Parse(request.Text, Clean(request.Provider));
            if (parsed.Error is not null)
                return Results.Json(DeckMapper.Failed(version, lang, parsed), ContractsJsonContext.Default.AnalyzeResponse);

            var collection = Match(host, parsed);
            var engine = new DeckEngine(host.Index!);
            var eager = Math.Clamp(request.Eager ?? DefaultEager, 0, MaxEager);
            var result = engine.AnalyzeAll(collection, format, eager);
            return Results.Json(DeckMapper.ToResponse(version, lang, parsed, collection, result, host.Index!), ContractsJsonContext.Default.AnalyzeResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/build", (BuildRequest request, IndexHost host) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (request.Text is null || string.IsNullOrEmpty(request.UnitId)) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "text and unitId are required.");
            if (request.Text.Length > MaxTextChars) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxTextChars} characters per request.");

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = ParseFormat(request.Format);
            var parsed = ProviderDetector.Parse(request.Text, Clean(request.Provider));
            if (parsed.Error is not null) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: parsed.Error);

            var engine = new DeckEngine(host.Index!);
            var unit = engine.Units.FirstOrDefault(u => string.Equals(u.Id, request.UnitId, StringComparison.Ordinal));
            if (unit is null) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown deck.");
            var collection = Match(host, parsed);
            var feasibility = engine.Score(unit, collection, format);
            if (!feasibility.PassesGate) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "This deck cannot be built from the collection.");
            var deck = engine.Build(feasibility, format);
            return Results.Json(DeckMapper.ToDeck(deck, host.Index!, lang), ContractsJsonContext.Default.DeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // Player.log files stream through the parser; nothing is stored, only the compact JSON goes back.
        app.MapPost("/api/arena/parse", async (HttpContext context, CancellationToken ct) =>
        {
            var request = context.Request;
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
                || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(contentType.Boundary.Value))
                return Results.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType, title: "multipart/form-data with the log files expected.");

            var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = MaxArenaUploadBytes;

            var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value!;
            var reader = new MultipartReader(boundary, request.Body);
            var arena = new ArenaCollection();
            var files = 0;
            while (await reader.ReadNextSectionAsync(ct) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) || !disposition.IsFileDisposition()) continue;
                if (++files > MaxArenaFiles) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxArenaFiles} files per upload.");
                using var text = new StreamReader(section.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
                await ArenaLogParser.ParseAsync(text, arena, ct);
            }
            if (files == 0) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "No files in the upload.");
            return Results.Json(new ArenaParseResponse(arena.ToJson(), DeckMapper.ToArenaInfo(arena.Info), arena.Cards.Count), ContractsJsonContext.Default.ArenaParseResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }

    private static Collection Match(IndexHost host, ParsedCollection parsed)
    {
        host.Lookup!.Preload(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
        return new CollectionMatcher(host.Index!, host.Lookup, host.ArenaIds).Match(parsed.Rows);
    }

    private static Format? ParseFormat(string? key) => Formats.TryParse(key, out var f) ? f : null;

    private static string? Clean(string? provider)
        => string.IsNullOrWhiteSpace(provider) || string.Equals(provider, "auto", StringComparison.OrdinalIgnoreCase) ? null : provider.Trim();
}
