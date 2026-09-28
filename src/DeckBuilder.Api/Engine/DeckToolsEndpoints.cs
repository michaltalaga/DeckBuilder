using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using DeckBuilder.Api.Ai;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using Collection = DeckBuilder.Core.Matching.Collection;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Improve;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;
using DeckBuilder.Core.Workflow;
using Microsoft.EntityFrameworkCore;

namespace DeckBuilder.Api.Engine;

/// <summary>
/// One deck as a card list: its numbers for any list (a changed or saved deck), the guide to playing it and suggested
/// improvements (Claude, as jobs), and the decks a user kept.
/// </summary>
public static class DeckToolsEndpoints
{
    public const int MaxListEntries = 120;
    public const int MaxListCopies = 250;
    public const int MaxBudgetPerRarity = 60;
    /// <summary>Cards a single suggestion may add; a deck built from scratch can ask for a whole deck’s worth.</summary>
    public const int MaxChanges = 60;

    public static IEndpointRouteBuilder MapDeckToolsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/decks/evaluate", async (EvaluateRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            var (ctx, error) = await ContextAsync(host, request.UnitId, request.Cards, request.Format, request.Lang, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (ctx is null) return error!;
            return Results.Json(DeckMapper.ToDeck(ctx.Deck, host.Index!, ctx.Lang), ContractsJsonContext.Default.DeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/resolve", async (ResolveDeckRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            var (ctx, error) = await ContextAsync(host, request.UnitId, request.Cards, request.Format, request.Lang, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (ctx is null) return error!;
            var (additions, additionsError) = request.Additions is { Count: > 0 } ? ParseList(host, request.Additions) : ([], null);
            if (additions is null) return additionsError!;
            var keep = (request.Keep ?? []).Select(host.FindCard).OfType<Card>().ToList();

            var index = host.Index!;
            var resolution = new DeckImprover(index, index.Meta.Settings).Resolve(ctx.Deck, ctx.Collection, ctx.Format, additions, keep);
            var after = new DeckEngine(index).Evaluate(ctx.Unit, resolution.List, ctx.Collection, ctx.Format);
            var crafts = new int[4];
            foreach (var a in resolution.Added) crafts[(int)a.CraftRarity] += a.Craft;
            return Results.Json(new ResolveDeckResponse(
                resolution.List.Select(x => new DeckCardDto(x.Card.Name, x.Copies)).ToList(),
                resolution.Cuts.Select(x => new DeckCardDto(x.Card.Name, x.Copies)).ToList(),
                new DeckStatsDto(after.Synergy, after.LinksPerCard, Math.Round(after.AverageMv, 2), after.TotalCards),
                new WildcardsDto(crafts[0], crafts[1], crafts[2], crafts[3])), ContractsJsonContext.Default.ResolveDeckResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // The suggestions as swaps the player makes one at a time: after each, the rest are sized again for the deck as it is then.
        app.MapPost("/api/decks/swaps", async (SwapsRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            var b = request.Budget ?? new WildcardsDto(0, 0, 0, 0);
            if (new[] { b.Common, b.Uncommon, b.Rare, b.Mythic }.Any(n => n is < 0 or > MaxBudgetPerRarity))
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Budget: 0-{MaxBudgetPerRarity} per rarity.");
            if (request.Additions is not { Count: > 0 and <= MaxListEntries })
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"additions: 1-{MaxListEntries} cards.");
            var (ctx, error) = await ContextAsync(host, request.UnitId, request.Cards, request.Format, request.Lang, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (ctx is null) return error!;

            var index = host.Index!;
            var keep = (request.Keep ?? []).Select(host.FindCard).OfType<Card>().ToList();
            var asked = new List<Addition>();
            foreach (var s in request.Additions)
                if (s.Copies > 0 && FindNamed(host, s.Name ?? "") is { } card)
                    asked.Add(new Addition(s.Id ?? "", card.IsLand ? SwapKind.Mana : SwapKind.Synergy, card, Math.Min(s.Copies, 4), 0, Rarity.Common, 0, 0, 0, false));
            var options = new ImproveOptions { Budget = new WildcardBudget(b.Common, b.Uncommon, b.Rare, b.Mythic), MaxChanges = MaxChanges };
            var sized = new DeckImprover(index, index.Meta.Settings).Each(ctx.Deck, ctx.Collection, ctx.Format, asked, keep, options);
            var owned = Owned(ctx.Collection);
            return Results.Json(new SwapsResponse(sized.OfType<Addition>().Select(a => ToAddition(a, owned, index, ctx.Lang)).ToList()), ContractsJsonContext.Default.SwapsResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/guide", async (GuideRequest request, ClaimsPrincipal user, IndexHost host, IClaude claude, AiJobs jobs, ExternalProviders providers, CancellationToken ct) =>
        {
            var (ctx, error) = await ContextAsync(host, request.UnitId, request.Cards, request.Format, request.Lang, null, null, null, user, null, ct);
            if (ctx is null) return error!;
            var key = AiJobs.Key(GuidePrompt.Version, claude.Model, DeckMapper.LangCode(ctx.Lang), FormatKey(ctx.Format), ctx.Unit.Id, ListKey(ctx.List));

            if (!request.Refresh && await jobs.CachedAsync(key, ct) is { } cached)
                return Guide(new GuideResponse("ready", JsonSerializer.Deserialize(cached.Json, ContractsJsonContext.Default.GuideDto)));
            if (jobs.Running(key) is { } running) return Guide(new GuideResponse("running", JobId: running.Id));
            if (request.CachedOnly) return Guide(new GuideResponse("none"));
            var (userId, refusal) = await MayAskAsync(user, claude, jobs, providers, ct);
            if (refusal is not null) return Guide(new GuideResponse(refusal));

            var texts = await host.TextsAsync();
            var brief = DeckBrief.Of(ctx.Deck, host.Index!, texts, ctx.Format);
            var lang = ctx.Lang;
            var job = jobs.Start(key, "guide", userId, async token =>
            {
                var answer = await claude.AskAsync(GuidePrompt.System(lang), GuidePrompt.Schema(brief.Ids), GuidePrompt.Input(brief), token);
                var guide = GuidePrompt.Read(answer, brief, DateTime.UtcNow);
                if (guide.Plan.Length == 0) throw new InvalidDataException("The guide came back empty.");
                return JsonSerializer.Serialize(guide, ContractsJsonContext.Default.GuideDto);
            });
            return Guide(new GuideResponse("running", JobId: job.Id));
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/improve", async (ImproveRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, IClaude claude, AiJobs jobs, ExternalProviders providers, CancellationToken ct) =>
        {
            var b = request.Budget ?? new WildcardsDto(0, 0, 0, 0);
            if (new[] { b.Common, b.Uncommon, b.Rare, b.Mythic }.Any(n => n is < 0 or > MaxBudgetPerRarity) || request.MaxChanges is < 1 or > MaxChanges)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Budget: 0-{MaxBudgetPerRarity} per rarity; changes: 1-{MaxChanges}.");
            var (ctx, error) = await ContextAsync(host, request.UnitId, request.Cards, request.Format, request.Lang, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (ctx is null) return error!;

            var index = host.Index!;
            var texts = await host.TextsAsync();
            // A deck built card by card gets its lands from the engine, takes cards that add no links (removal, card draw) and never
            // loses the cards the player pinned.
            var building = CustomDecks.TryParseUnitId(ctx.Unit.Id, out _);
            var options = new ImproveOptions
            {
                Budget = new WildcardBudget(b.Common, b.Uncommon, b.Rare, b.Mythic),
                MaxChanges = request.MaxChanges,
                MaxMana = building ? 0 : 8,
                RequireGain = !building,
                Text = texts.Count > 0 ? card => texts.Get(card.Id) : null,
            };
            var pinned = (request.Keep ?? []).Select(host.FindCard).OfType<Card>().ToList();
            var improver = new DeckImprover(index, index.Meta.Settings);
            var improvement = improver.Suggest(ctx.Deck, ctx.Collection, ctx.Format, options, pinned);
            var owned = Owned(ctx.Collection);
            var additions = improvement.Menu.Select(a => ToAddition(a, owned, index, ctx.Lang)).ToList();
            var plan = improvement.Plan.Select(a => ToAddition(a, owned, index, ctx.Lang)).ToList();
            ImproveResponse Response(string status, ReviewDto? review = null, string? jobId = null)
                => new(ctx.Deck.Synergy, additions, plan, status, review, jobId);

            if (!request.Review || (improvement.Menu.Count == 0 && !building)) return Improve(Response("off"));
            var menuKey = string.Join(';', improvement.Menu.Select(a => $"{a.Id}:{a.Card.Id}x{a.Copies}c{a.Craft}"));
            var key = AiJobs.Key(building ? BuildPrompt.Version : ReviewPrompt.Version, claude.Model, DeckMapper.LangCode(ctx.Lang), FormatKey(ctx.Format), ctx.Unit.Id,
                ListKey(ctx.List), $"{b.Common}/{b.Uncommon}/{b.Rare}/{b.Mythic}/{request.MaxChanges}", menuKey, string.Join(',', pinned.Select(c => c.Id).Order()));
            if (await jobs.CachedAsync(key, ct) is { } cached)
                return Improve(Response("ready", JsonSerializer.Deserialize(cached.Json, ContractsJsonContext.Default.ReviewDto)));
            if (jobs.Running(key) is { } running) return Improve(Response("running", jobId: running.Id));
            var (userId, refusal) = await MayAskAsync(user, claude, jobs, providers, ct);
            if (refusal is not null) return Improve(Response(refusal));

            var brief = DeckBrief.Of(ctx.Deck, index, texts, ctx.Format);
            var lang = ctx.Lang;
            var deck = ctx.Deck;
            var collection = ctx.Collection;
            var format = ctx.Format;
            var menu = improvement.Menu;
            var unit = ctx.Unit;
            var job = jobs.Start(key, "review", userId, async token =>
            {
                ReviewDto review;
                if (building)
                {
                    // Never more cards than the player asked for, and never more than the deck has room for.
                    var free = Math.Clamp(DeckAssembler.DeckSize - deck.TotalCards, 0, options.MaxChanges);
                    var answer = await claude.AskAsync(BuildPrompt.System(lang), BuildPrompt.Schema(menu.Select(a => a.Id).ToList(), brief.Ids),
                        BuildPrompt.Input(brief, free, pinned.Select(c => c.Name).ToList(), menu, options, OwnedSpells(collection, unit, format, deck), index, texts), token);
                    var read = BuildPrompt.Read(answer, menu, brief);
                    // Named cards count only when the card data allows them in this deck; the engine then treats them like its own.
                    var dropped = new List<string>();
                    var named = new List<(Addition Addition, string Why)>();
                    foreach (var n in read.Named)
                    {
                        var card = FindNamed(host, n.Name);
                        var fromMenu = card is null ? null : menu.FirstOrDefault(a => a.Card.Id == card.Id);
                        if (fromMenu is not null) named.Add((fromMenu with { Copies = n.Copies }, n.Why));
                        else if (card is null || card.IsLand || !Colors.IsSubsetOf(card.Identity, unit.Colors) || (format is { } f && !card.IsLegal(f))) dropped.Add(n.Name);
                        else named.Add((new Addition("n" + (named.Count + 1), SwapKind.Synergy, card, n.Copies, 0, Rarity.Common, 0, 0, 0, false), n.Why));
                    }
                    var keep = pinned.Concat(read.Keep.Select(name => deck.Spells.Concat(deck.NonbasicLands).First(e => e.Card.Name == name).Card)).ToList();
                    var ordered = read.Picks.Concat(named).ToList();
                    var chosen = improver.Select(deck, collection, format, ordered.Select(p => p.Addition), keep, options);
                    // Named cards that did not fit with the picks (budget, card count) stay on offer, as they could come in alone.
                    var others = new List<ReviewPickDto>();
                    foreach (var (addition, text) in named)
                    {
                        if (chosen.Any(c => c.Card.Id == addition.Card.Id)) continue;
                        var alone = improver.Select(deck, collection, format, [addition], keep, options);
                        if (alone.Count == 0) dropped.Add(addition.Card.Name);
                        else others.Add(new ReviewPickDto(ToAddition(alone[0] with { Id = addition.Id }, owned, index, lang), text));
                    }
                    var why = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var (addition, text) in ordered) why.TryAdd(addition.Id, text);
                    review = new ReviewDto(
                        read.Summary,
                        chosen.Select(a => new ReviewPickDto(ToAddition(a, owned, index, lang), why.GetValueOrDefault(a.Id, ""))).ToList(),
                        read.Keep,
                        read.Flags.Select(f => new ReviewPickDto(ToAddition(f.Addition, owned, index, lang), f.Why)).ToList(),
                        DateTime.UtcNow,
                        dropped.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        others);
                }
                else
                {
                    var answer = await claude.AskAsync(ReviewPrompt.System(lang), ReviewPrompt.Schema(menu.Select(a => a.Id).ToList(), brief.Ids),
                        ReviewPrompt.Input(brief, menu, options, index, texts), token);
                    var read = ReviewPrompt.Read(answer, menu, brief);
                    // Claude's picks as they fit together, in Claude's order: budget, change limit, and its keeps never cut.
                    var keep = pinned.Concat(read.Keep.Select(name => deck.Spells.Concat(deck.NonbasicLands).First(e => e.Card.Name == name).Card)).ToList();
                    var chosen = improver.Select(deck, collection, format, read.Picks.Select(p => p.Addition), keep, options);
                    var why = read.Picks.ToDictionary(p => p.Addition.Id, p => p.Why, StringComparer.Ordinal);
                    review = new ReviewDto(
                        read.Summary,
                        chosen.Select(a => new ReviewPickDto(ToAddition(a, owned, index, lang), why.GetValueOrDefault(a.Id, ""))).ToList(),
                        read.Keep,
                        read.Flags.Select(f => new ReviewPickDto(ToAddition(f.Addition, owned, index, lang), f.Why)).ToList(),
                        DateTime.UtcNow);
                }
                return JsonSerializer.Serialize(review, ContractsJsonContext.Default.ReviewDto);
            });
            return Improve(Response("running", jobId: job.Id));
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapGet("/api/ai/jobs/{id}", (string id, AiJobs jobs) =>
        {
            var job = jobs.Get(id);
            if (job is null) return Results.NotFound();
            var status = job.Status;
            GuideDto? guide = null;
            ReviewDto? review = null;
            if (status == "done")
            {
                var json = job.Answer.Result;
                if (job.Kind == "guide") guide = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.GuideDto);
                else review = JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ReviewDto);
            }
            return Results.Json(new AiJobDto(status, job.Kind, guide, review, job.Error), ContractsJsonContext.Default.AiJobDto);
        });

        app.MapGet("/api/saved-decks", async (string? lang, ClaimsPrincipal user, IndexHost host, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            var language = DeckMapper.ParseLang(lang);
            var engine = host.IsReady ? new DeckEngine(host.Index!) : null;
            var saved = await db.SavedDecks.AsNoTracking().Where(d => d.UserId == userId).OrderByDescending(d => d.UpdatedAt).ToListAsync(ct);
            var list = saved.Select(d => ToSaved(d, engine, language)).ToList();
            return Results.Json(list, ContractsJsonContext.Default.IReadOnlyListSavedDeckDto);
        });

        app.MapPut("/api/saved-decks/{unitId}", async (string unitId, SaveDeckRequest request, ClaimsPrincipal user, IndexHost host, AppDbContext db, string? lang, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var engine = new DeckEngine(host.Index!);
            if (engine.Units.All(u => u.Id != unitId)) return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown deck.");
            var (list, error) = ParseList(host, request.Cards);
            if (list is null) return error!;

            var now = DateTime.UtcNow;
            var cards = JsonSerializer.Serialize(list.Select(x => new DeckCardDto(x.Card.Name, x.Copies)).ToList(), ContractsJsonContext.Default.IReadOnlyListDeckCardDto);
            var deck = await db.SavedDecks.FirstOrDefaultAsync(d => d.UserId == userId && d.UnitId == unitId, ct);
            if (deck is null)
            {
                deck = new SavedDeck { UserId = userId, UnitId = unitId, CreatedAt = now };
                db.SavedDecks.Add(deck);
            }
            deck.Format = string.IsNullOrWhiteSpace(request.Format) ? null : request.Format.Trim().ToLowerInvariant();
            deck.CardsJson = cards;
            deck.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            return Results.Json(ToSaved(deck, engine, DeckMapper.ParseLang(lang)), ContractsJsonContext.Default.SavedDeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapDelete("/api/saved-decks/{unitId}", async (string unitId, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            await db.SavedDecks.Where(d => d.UserId == userId && d.UnitId == unitId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/complete", async (CompleteDeckRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (list, error) = request.Cards is { Count: > 0 } ? ParseList(host, request.Cards) : ([], null);
            if (list is null) return error!;
            var (collection, sourceError) = await CollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return sourceError!;
            var index = host.Index!;
            // The deck's colors: the ones picked, and every color its cards need.
            var colors = Colors.Parse(request.Colors);
            foreach (var (card, _) in list)
                if (!card.IsBasicLand) colors |= card.Identity;
            var deck = new DeckEngine(index).Complete(CustomDecks.Unit(index, colors), list, collection, AnalyzeEndpoints.ParseFormat(request.Format), request.Lands != false);
            return Results.Json(DeckMapper.ToDeck(deck, index, DeckMapper.ParseLang(request.Lang)), ContractsJsonContext.Default.DeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapGet("/api/custom-decks", async (ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            var decks = await db.CustomDecks.AsNoTracking().Where(d => d.UserId == userId).ToListAsync(ct);
            return Results.Json(decks.OrderByDescending(d => d.UpdatedAt).Select(ToCustom).ToList(), ContractsJsonContext.Default.IReadOnlyListCustomDeckDto);
        });

        app.MapPost("/api/custom-decks", async (SaveCustomDeckRequest request, ClaimsPrincipal user, IndexHost host, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (deck, error) = ReadCustom(host, request);
            if (deck is null) return error!;
            deck.Id = Guid.NewGuid();
            deck.UserId = userId;
            deck.CreatedAt = deck.UpdatedAt = DateTime.UtcNow;
            db.CustomDecks.Add(deck);
            await db.SaveChangesAsync(ct);
            return Results.Json(ToCustom(deck), ContractsJsonContext.Default.CustomDeckDto, statusCode: StatusCodes.Status201Created);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // A deck list pasted from MTG Arena (or Moxfield, Archidekt) kept as a deck of one's own: its cards are looked up the way a
        // collection import looks them up, the sideboard stays out, and nothing is pinned, so suggestions may still cut cards.
        // With "into" the list replaces the cards of that deck instead, which is how the deck is edited as text.
        app.MapPost("/api/custom-decks/import", async (ImportDeckRequest request, ClaimsPrincipal user, IndexHost host, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var text = request.Text ?? "";
            if (text.Length > AnalyzeEndpoints.MaxTextChars) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "too-long");
            var list = TextListParser.ReadDeck(text);
            if (list.Deck.Count == 0) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "empty");

            host.Lookup!.Preload(list.Deck.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
            var found = new CollectionMatcher(host.Index!, host.Lookup, host.ArenaIds).Match(list.Deck);
            var cards = found.Cards
                .OrderBy(o => o.Printings.Min(p => p.Line))
                .Select(o => new DeckCardDto(o.Card.Name, o.Quantity))
                .ToList();
            if (cards.Count == 0) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "no-cards");

            CustomDeck deck;
            if (request.Into is { } into)
            {
                var target = await db.CustomDecks.FirstOrDefaultAsync(d => d.Id == into && d.UserId == userId, ct);
                if (target is null) return Results.NotFound();
                // The list replaces the cards only: the deck keeps its own name, colors and format, and the pins still in it.
                var pinned = JsonSerializer.Deserialize(target.PinnedJson, ContractsJsonContext.Default.IReadOnlyListString) ?? [];
                var (changed, changeError) = ReadCustom(host, new SaveCustomDeckRequest(target.Name, target.Colors, cards, pinned, target.Format));
                if (changed is null) return changeError!;
                target.CardsJson = changed.CardsJson;
                target.PinnedJson = changed.PinnedJson;
                target.UpdatedAt = DateTime.UtcNow;
                deck = target;
            }
            else
            {
                var name = (list.Name ?? request.Name ?? "").Trim();
                if (name.Length == 0) name = "Imported deck";
                var (created, createError) = ReadCustom(host, new SaveCustomDeckRequest(name.Length > 100 ? name[..100] : name, "", cards, [], null));
                if (created is null) return createError!;
                created.Id = Guid.NewGuid();
                created.UserId = userId;
                created.CreatedAt = created.UpdatedAt = DateTime.UtcNow;
                db.CustomDecks.Add(created);
                deck = created;
            }
            await db.SaveChangesAsync(ct);

            var sideboard = list.Sideboard
                .Where(r => r.Quantity > 0)
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new DeckCardDto(g.First().Name, g.Sum(r => r.Quantity)))
                .ToList();
            var unmatched = found.Report.Unmatched.Select(u => new UnmatchedDto(u.Line, u.Name, u.Quantity, u.Suggestion)).ToList();
            return Results.Json(new ImportDeckResponse(ToCustom(deck), sideboard, unmatched), ContractsJsonContext.Default.ImportDeckResponse,
                statusCode: request.Into is null ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPut("/api/custom-decks/{id:guid}", async (Guid id, SaveCustomDeckRequest request, ClaimsPrincipal user, IndexHost host, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var deck = await db.CustomDecks.FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId, ct);
            if (deck is null) return Results.NotFound();
            var (changed, error) = ReadCustom(host, request);
            if (changed is null) return error!;
            deck.Name = changed.Name;
            deck.Colors = changed.Colors;
            deck.Format = changed.Format;
            deck.CardsJson = changed.CardsJson;
            deck.PinnedJson = changed.PinnedJson;
            deck.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Json(ToCustom(deck), ContractsJsonContext.Default.CustomDeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapDelete("/api/custom-decks/{id:guid}", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            await db.CustomDecks.Where(d => d.Id == id && d.UserId == userId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }

    private sealed record DeckContext(AnalysisUnit Unit, List<(Card Card, int Copies)> List, Collection Collection, Deck Deck, Format? Format, Language Lang);

    /// <summary>The unit, the parsed list, the owned cards (none without a source) and the deck of the list.</summary>
    private static async Task<(DeckContext? Context, IResult? Error)> ContextAsync(
        IndexHost host, string? unitId, IReadOnlyList<DeckCardDto>? cards, string? formatKey, string? langCode,
        string? text, string? provider, IReadOnlyList<Guid>? collectionIds, ClaimsPrincipal user, CollectionsService? collections, CancellationToken ct)
    {
        if (!host.IsReady) return (null, Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error));
        var engine = new DeckEngine(host.Index!);
        var unit = CustomDecks.TryParseUnitId(unitId, out var customColors)
            ? CustomDecks.Unit(host.Index!, customColors)
            : engine.Units.FirstOrDefault(u => string.Equals(u.Id, unitId, StringComparison.Ordinal));
        if (unit is null) return (null, Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown deck."));
        var (list, error) = ParseList(host, cards);
        if (list is null) return (null, error);

        var (collection, sourceError) = await CollectionAsync(host, text, provider, collectionIds, user, collections, ct);
        if (collection is null) return (null, sourceError);
        var format = AnalyzeEndpoints.ParseFormat(formatKey);
        var deck = engine.Evaluate(unit, list, collection, format);
        return (new DeckContext(unit, list, collection, deck, format, DeckMapper.ParseLang(langCode)), null);
    }

    private static (List<(Card Card, int Copies)>? List, IResult? Error) ParseList(IndexHost host, IReadOnlyList<DeckCardDto>? cards)
    {
        if (cards is null || cards.Count == 0) return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "cards is required."));
        if (cards.Count > MaxListEntries || cards.Sum(c => Math.Max(0, c.Copies)) > MaxListCopies)
            return (null, Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: $"At most {MaxListEntries} cards and {MaxListCopies} copies."));
        var list = new List<(Card, int)>(cards.Count);
        foreach (var c in cards)
        {
            if (c.Copies <= 0) continue;
            var card = FindNamed(host, c.Name ?? "");
            if (card is null) return (null, Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "unknown-card: " + c.Name));
            list.Add((card, c.Copies));
        }
        return list.Count == 0 ? (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "cards is empty.")) : (list, null);
    }

    /// <summary>Who asks, or why Claude cannot be asked: "unavailable", "signin" (the server has sign-in and the user is out) or "limit".</summary>
    private static async Task<(Guid? UserId, string? Refusal)> MayAskAsync(ClaimsPrincipal user, IClaude claude, AiJobs jobs, ExternalProviders providers, CancellationToken ct)
    {
        if (!claude.Available) return (null, "unavailable");
        var id = CollectionEndpoints.UserId(user);
        if (id == Guid.Empty && providers.Enabled.Count > 0) return (null, "signin");
        Guid? userId = id == Guid.Empty ? null : id;
        return await jobs.UnderLimitAsync(userId, ct) ? (userId, null) : (userId, "limit");
    }

    /// <summary>The owned cards of the source (collection text or stored collections); none without a source.</summary>
    private static async Task<(Collection? Collection, IResult? Error)> CollectionAsync(
        IndexHost host, string? text, string? provider, IReadOnlyList<Guid>? collectionIds, ClaimsPrincipal user, CollectionsService? collections, CancellationToken ct)
    {
        if (collections is null || (text is null && collectionIds is not { Count: > 0 })) return (new Collection([], new MatchReport()), null);
        var (parsed, error) = await AnalyzeEndpoints.SourceAsync(text, provider, collectionIds, user, collections, ct);
        if (error is not null || parsed is null) return (null, error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest));
        return (parsed.Error is null ? AnalyzeEndpoints.Match(host, parsed) : new Collection([], new MatchReport()), null);
    }

    /// <summary>The name, colors, cards and pins of a custom deck as sent, with card names made canonical; or why they cannot be kept.</summary>
    private static (CustomDeck? Deck, IResult? Error) ReadCustom(IndexHost host, SaveCustomDeckRequest request)
    {
        var name = (request.Name ?? "").Trim();
        if (name.Length is 0 or > 100) return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "name is required (at most 100 characters)."));
        var colors = request.Colors ?? "";
        if (colors.Any(c => "WUBRG".IndexOf(char.ToUpperInvariant(c)) < 0)) return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "colors are W, U, B, R and G."));
        var cards = new List<DeckCardDto>();
        if (request.Cards is { Count: > 0 })
        {
            var (list, error) = ParseList(host, request.Cards);
            if (list is null) return (null, error);
            cards = list.GroupBy(x => x.Card.Name).Select(g => new DeckCardDto(g.Key, g.Sum(x => x.Copies))).ToList();
        }
        var pinned = (request.Pinned ?? []).Select(host.FindCard).OfType<Card>().Select(c => c.Name).Where(n => cards.Any(c => c.Name == n)).Distinct().ToList();
        var picked = Colors.Parse(colors);
        var format = (request.Format ?? "").Trim().ToLowerInvariant();
        if (format.Length > 0 && AnalyzeEndpoints.ParseFormat(format) is null)
            return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "format is not one this app knows."));
        return (new CustomDeck
        {
            Name = name,
            Colors = picked == Color.None ? "" : Colors.ToCode(picked),
            Format = format,
            CardsJson = JsonSerializer.Serialize<IReadOnlyList<DeckCardDto>>(cards, ContractsJsonContext.Default.IReadOnlyListDeckCardDto),
            PinnedJson = JsonSerializer.Serialize<IReadOnlyList<string>>(pinned, ContractsJsonContext.Default.IReadOnlyListString),
        }, null);
    }

    private static CustomDeckDto ToCustom(CustomDeck d) => new(
        d.Id,
        d.Name,
        d.Colors,
        string.IsNullOrEmpty(d.Format) ? null : d.Format,
        JsonSerializer.Deserialize(d.CardsJson, ContractsJsonContext.Default.IReadOnlyListDeckCardDto) ?? [],
        JsonSerializer.Deserialize(d.PinnedJson, ContractsJsonContext.Default.IReadOnlyListString) ?? [],
        d.UpdatedAt);

    /// <summary>A card Claude named: the exact card name, else the card or face with that name in any case and punctuation.</summary>
    private static Card? FindNamed(IndexHost host, string name)
    {
        if (host.FindCard(name) is { } exact) return exact;
        var key = NameKey.Normalize(name);
        return host.Index!.FindByName(key).FirstOrDefault() ?? host.Index.FindByFaceName(key).FirstOrDefault();
    }

    /// <summary>Owned spells in the deck's colors and format that the deck does not play yet, most copies first (at most 400).</summary>
    private static List<(Card Card, int Copies)> OwnedSpells(Collection collection, AnalysisUnit unit, Format? format, Deck deck)
    {
        var inDeck = deck.Spells.Select(e => e.Card.Id).ToHashSet();
        return collection.Cards
            .Where(o => !o.Card.IsLand && !inDeck.Contains(o.Card.Id) && Colors.IsSubsetOf(o.Card.Identity, unit.Colors) && (format is not { } f || o.Card.IsLegal(f)))
            .OrderByDescending(o => o.Quantity).ThenBy(o => o.Card.Name, StringComparer.Ordinal)
            .Take(400)
            .Select(o => (o.Card, Math.Min(4, o.Quantity)))
            .ToList();
    }

    private static Dictionary<int, int> Owned(Collection collection)
    {
        var owned = new Dictionary<int, int>(collection.Cards.Count);
        foreach (var o in collection.Cards) owned[o.Card.Id] = o.Quantity;
        return owned;
    }

    public static AdditionDto ToAddition(Addition a, IReadOnlyDictionary<int, int> owned, CardIndex index, Language lang)
    {
        var pl = lang == Language.Pl;
        string reason;
        if (a.Kind == SwapKind.Mana)
        {
            reason = pl ? $"+{a.SourceGain} źródeł many" : $"+{a.SourceGain} mana sources";
            if (a.Tapped) reason += pl ? " · wchodzi tapnięty" : " · enters tapped";
        }
        else
        {
            var links = Texts.Links(a.LinkThemes, index, lang);
            reason = (pl ? $"współgra z {a.Links} kartami" : $"works with {a.Links} cards") + (links.Length > 0 ? " · " + links : "");
        }
        return new AdditionDto(
            a.Id,
            a.Kind == SwapKind.Mana ? "mana" : "synergy",
            Card(a.Card),
            a.Copies,
            owned.GetValueOrDefault(a.Card.Id),
            a.Craft,
            DeckMapper.RarityKey(a.CraftRarity),
            a.Links,
            Math.Round(a.SynergyGain, 1),
            a.SourceGain,
            a.Tapped,
            reason,
            a.Cuts.Select(c => new DeckCardDto(c.Card.Name, c.Copies)).ToList());

        static CardRefDto Card(Card card) => new(
            card.Name,
            card.ManaCostText,
            card.TypeLine,
            CardImages.Url(card, null),
            CardImages.Url(card, null, "normal"),
            card.HasBackFace ? CardImages.Url(card, null, "normal", back: true) : null);
    }

    private static SavedDeckDto ToSaved(SavedDeck d, DeckEngine? engine, Language lang)
    {
        var unit = engine?.Units.FirstOrDefault(u => u.Id == d.UnitId);
        var cards = JsonSerializer.Deserialize(d.CardsJson, ContractsJsonContext.Default.IReadOnlyListDeckCardDto) ?? [];
        return new SavedDeckDto(d.UnitId, unit?.Archetype.Name.Get(lang) ?? d.UnitId, unit?.ColorCode ?? "", d.Format, cards, d.UpdatedAt);
    }

    /// <summary>The list in a canonical order: the same cards in any order are the same deck.</summary>
    private static string ListKey(IEnumerable<(Card Card, int Copies)> list)
        => string.Join(',', list.GroupBy(x => x.Card.Id).Select(g => (Id: g.Key, Copies: g.Sum(x => x.Copies))).OrderBy(x => x.Id)
            .Select(x => x.Id.ToString(CultureInfo.InvariantCulture) + "x" + x.Copies.ToString(CultureInfo.InvariantCulture)));

    private static string FormatKey(Format? format) => format is { } f ? Formats.Key(f) : "any";

    private static IResult Guide(GuideResponse response) => Results.Json(response, ContractsJsonContext.Default.GuideResponse);

    private static IResult Improve(ImproveResponse response) => Results.Json(response, ContractsJsonContext.Default.ImproveResponse);
}
