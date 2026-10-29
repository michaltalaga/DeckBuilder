using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using DeckBuilder.Api.Ai;
using DeckBuilder.Api.Auth;
using DeckBuilder.Api.Data;
using Collection = DeckBuilder.Core.Matching.Collection;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Llm;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using Microsoft.EntityFrameworkCore;

namespace DeckBuilder.Api.Engine;

/// <summary>
/// Decks built and changed by Claude from the player's own cards (Build, Suggest and Improve, What can I build?) and conversations
/// about them (Ask), as jobs the page polls with their answers kept under the hash of what they were asked from; the guide to playing
/// a deck; the numbers of any deck list; and the decks a signed-in user keeps, with their conversations.
/// </summary>
public static class DeckToolsEndpoints
{
    public const int MaxListEntries = 120;
    public const int MaxListCopies = 250;
    public const int MaxBudgetPerRarity = 60;
    /// <summary>Card copies a single suggestion may bring in: a deck started by hand can ask for a whole deck's worth.</summary>
    public const int MaxChanges = 60;
    /// <summary>Characters of a request in the player's own words.</summary>
    public const int MaxRequestChars = 400;
    /// <summary>Characters of a message to Claude about a deck (Ask), and of the player's comment on a round of suggestions.</summary>
    public const int MaxMessageChars = 1000;
    /// <summary>Earlier rounds of suggestions sent back with the player's comments, the newest; older ones are dropped.</summary>
    public const int MaxRounds = 20;
    /// <summary>Messages of a conversation kept with a deck, the newest; older ones are dropped.</summary>
    public const int MaxChatMessages = 200;
    /// <summary>Characters of one message's text kept.</summary>
    public const int MaxChatText = 6000;
    /// <summary>Size of a conversation kept with a deck, as JSON; past it, the oldest messages are dropped.</summary>
    public const int MaxChatJson = 1_000_000;

    public static IEndpointRouteBuilder MapDeckToolsEndpoints(this IEndpointRouteBuilder app)
    {
        // Build: Claude designs a deck from the cards of the source; the app checks it, builds its mana base and saves nothing (the app
        // keeps the deck it gets back).
        app.MapPost("/api/decks/build", async (BuildDeckRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, ILanguageModel model, AiJobs jobs,
            ExternalProviders providers, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (BadBudget(request.Budget) is { } badBudget) return badBudget;
            var text = (request.Request ?? "").Trim();
            if (text.Length > MaxRequestChars) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"request: at most {MaxRequestChars} characters.");
            var (collection, error) = await SourceCollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return error!;

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var colors = ParseColors(request.Colors);
            var asked = new DeckRequest { Text = text, Format = format, Colors = colors, Budget = Budget(request.Budget), Language = lang };
            var key = AiJobs.Key(DesignPrompts.Version, "build", model.Name, host.Manifest!.Version, DeckMapper.LangCode(lang), FormatKey(format), ColorsKey(colors),
                BudgetKey(asked.Budget), text, CollectionKey(collection));
            var (status, json, jobId) = await AnswerAsync(key, "build", request.Refresh, user, model, jobs, providers, ct, async token =>
            {
                var designer = new DeckDesigner(host.Index!, await host.TextsAsync(), model);
                var deck = await designer.BuildAsync(asked, collection, token);
                return JsonSerializer.Serialize(DeckMapper.ToDesign(deck, format, DeckLists.Owned(collection)), ContractsJsonContext.Default.DesignDto);
            });
            var design = json is null ? null : JsonSerializer.Deserialize(json, ContractsJsonContext.Default.DesignDto);
            return Results.Json(new DesignResponse(status, design, jobId), ContractsJsonContext.Default.DesignResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // Suggest and Improve: the next cards for a deck so far, or swaps for a full one, every one checked; with the earlier rounds the
        // player commented on, the suggestions revised as the comments ask.
        app.MapPost("/api/decks/suggest", async (SuggestRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, ILanguageModel model, AiJobs jobs,
            ExternalProviders providers, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            if (BadBudget(request.Budget) is { } badBudget) return badBudget;
            if (request.MaxCopies is < 1 or > MaxChanges) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"maxCopies: 1-{MaxChanges}.");
            var text = (request.Request ?? "").Trim();
            if (text.Length > MaxRequestChars) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"request: at most {MaxRequestChars} characters.");
            var (rounds, roundsError) = Rounds(request.Rounds);
            if (rounds is null) return roundsError!;
            var (list, listError) = ParseList(host, request.Cards);
            if (list is null) return listError!;
            var (collection, error) = await SourceCollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return error!;

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var plan = DeckMapper.FromPlan(request.Plan);
            var pinned = (request.Pinned ?? []).Select(host.FindCard).OfType<Card>().Select(c => c.Name).Where(n => list.Any(x => x.Card.Name == n)).Distinct().Order(StringComparer.Ordinal).ToList();
            var deck = new DeckSoFar { Cards = list, Pinned = pinned, Plan = plan, Colors = ParseColors(request.Colors) ?? Color.None, MaxCopies = request.MaxCopies };
            var asked = new DeckRequest { Text = text, Format = format, Budget = Budget(request.Budget), Language = lang };
            var key = AiJobs.Key(DesignPrompts.Version, "suggest", model.Name, host.Manifest!.Version, DeckMapper.LangCode(lang), FormatKey(format), Colors.ToCode(deck.Colors),
                BudgetKey(asked.Budget), request.MaxCopies.ToString(CultureInfo.InvariantCulture), text, ListKey(list), string.Join(',', pinned), PlanKey(plan), CollectionKey(collection));
            // A revision is that question with the rounds the player commented on.
            if (rounds.Count > 0) key = AiJobs.Key(key, RoundsKey(rounds));
            var (status, json, jobId) = await AnswerAsync(key, "suggest", request.Refresh, user, model, jobs, providers, ct, async token =>
            {
                var designer = new DeckDesigner(host.Index!, await host.TextsAsync(), model);
                var changes = await designer.SuggestAsync(asked, deck, collection, rounds, token);
                return JsonSerializer.Serialize(DeckMapper.ToChanges(changes, DeckLists.Owned(collection)), ContractsJsonContext.Default.ChangesDto);
            });
            var result = json is null ? null : JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ChangesDto);
            return Results.Json(new ChangesResponse(status, result, jobId), ContractsJsonContext.Default.ChangesResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // Ask: Claude's reply to the player's message about a deck, with the conversation so far. Nothing changes: the changes the reply
        // proposes are checked as Suggest's are, and the player makes each one.
        app.MapPost("/api/decks/chat", async (DeckChatRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, ILanguageModel model, AiJobs jobs,
            ExternalProviders providers, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var message = (request.Message ?? "").Trim();
            if (message.Length is 0 or > MaxMessageChars) return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"message: 1-{MaxMessageChars} characters.");
            var (list, listError) = ParseList(host, request.Cards);
            if (list is null) return listError!;
            // Without a source the reply only has the deck's own cards: questions need no collection.
            var (collection, error) = await CollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return error!;

            var lang = DeckMapper.ParseLang(request.Lang);
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var plan = DeckMapper.FromPlan(request.Plan);
            var pinned = (request.Pinned ?? []).Select(host.FindCard).OfType<Card>().Select(c => c.Name).Where(n => list.Any(x => x.Card.Name == n)).Distinct().Order(StringComparer.Ordinal).ToList();
            var deck = new DeckSoFar { Cards = list, Pinned = pinned, Plan = plan, Colors = ParseColors(request.Colors) ?? Color.None, MaxCopies = MaxChanges };
            var conversation = Conversation(request.Conversation);
            var key = AiJobs.Key(DesignPrompts.ChatVersion, "chat", model.Name, host.Manifest!.Version, DeckMapper.LangCode(lang), FormatKey(format), Colors.ToCode(deck.Colors),
                ListKey(list), string.Join(',', pinned), PlanKey(plan), CollectionKey(collection), ConversationKey(conversation), message);
            var (status, json, jobId) = await AnswerAsync(key, "chat", refresh: false, user, model, jobs, providers, ct, async token =>
            {
                var designer = new DeckDesigner(host.Index!, await host.TextsAsync(), model);
                var reply = await designer.ChatAsync(new DeckRequest { Format = format, Language = lang }, deck, collection, conversation, message, token);
                return JsonSerializer.Serialize(DeckMapper.ToChatReply(reply, DeckLists.Owned(collection)), ContractsJsonContext.Default.ChatReplyDto);
            });
            var result = json is null ? null : JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ChatReplyDto);
            return Results.Json(new ChatResponse(status, result, jobId), ContractsJsonContext.Default.ChatResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // What can I build? Deck ideas from the whole collection of the source; picking one builds it.
        app.MapPost("/api/decks/ideas", async (IdeasRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, ILanguageModel model, AiJobs jobs,
            ExternalProviders providers, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (collection, error) = await SourceCollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return error!;
            var lang = DeckMapper.ParseLang(request.Lang);
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var colors = ParseColors(request.Colors);
            var asked = new DeckRequest { Format = format, Colors = colors, Language = lang };
            var key = AiJobs.Key(DesignPrompts.Version, "ideas", model.Name, host.Manifest!.Version, DeckMapper.LangCode(lang), FormatKey(format), ColorsKey(colors), CollectionKey(collection));
            var (status, json, jobId) = await AnswerAsync(key, "ideas", request.Refresh, user, model, jobs, providers, ct, async token =>
            {
                var designer = new DeckDesigner(host.Index!, await host.TextsAsync(), model);
                var ideas = await designer.IdeasAsync(asked, collection, token);
                return JsonSerializer.Serialize(DeckMapper.ToIdeas(ideas), ContractsJsonContext.Default.IdeasDto);
            });
            var result = json is null ? null : JsonSerializer.Deserialize(json, ContractsJsonContext.Default.IdeasDto);
            return Results.Json(new IdeasResponse(status, result, jobId), ContractsJsonContext.Default.IdeasResponse);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapPost("/api/decks/guide", async (GuideRequest request, ClaimsPrincipal user, IndexHost host, ILanguageModel model, AiJobs jobs, ExternalProviders providers, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (list, error) = ParseList(host, request.Cards);
            if (list is null) return error!;
            var lang = DeckMapper.ParseLang(request.Lang);
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var plan = DeckMapper.FromPlan(request.Plan);
            var key = AiJobs.Key(GuidePrompt.Version, model.Name, host.Manifest!.Version, DeckMapper.LangCode(lang), FormatKey(format), ListKey(list), PlanKey(plan));

            if (!request.Refresh && await jobs.CachedAsync(key, ct) is { } cached)
                return Guide(new GuideResponse("ready", JsonSerializer.Deserialize(cached.Json, ContractsJsonContext.Default.GuideDto)));
            if (jobs.Running(key) is { } running) return Guide(new GuideResponse("running", JobId: running.Id));
            if (request.CachedOnly) return Guide(new GuideResponse("none"));
            var (userId, refusal) = await MayAskAsync(user, model, jobs, providers, ct);
            if (refusal is not null) return Guide(new GuideResponse(refusal));

            var texts = await host.TextsAsync();
            var lists = new DeckLists(host.Index!, texts);
            var colors = list.Where(x => !x.Card.IsBasicLand).Aggregate(Color.None, (c, x) => c | x.Card.Identity);
            var (stats, _) = lists.Evaluate(list, colors, format, new Collection([], new MatchReport()), WildcardBudget.None, plan);
            var brief = DeckBrief.Of(list, colors, stats, plan, texts, format);
            var job = jobs.Start(key, "guide", userId, async token =>
            {
                var answer = await model.AskAsync(GuidePrompt.System(lang), GuidePrompt.Schema(brief.Ids), GuidePrompt.Input(brief), token);
                var guide = GuidePrompt.Read(answer, brief, DateTime.UtcNow);
                if (guide.Plan.Length == 0) throw new InvalidDataException("The guide came back empty.");
                return JsonSerializer.Serialize(guide, ContractsJsonContext.Default.GuideDto);
            });
            return Guide(new GuideResponse("running", JobId: job.Id));
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapGet("/api/ai/jobs/{id}", (string id, AiJobs jobs) =>
        {
            var job = jobs.Get(id);
            if (job is null) return Results.NotFound();
            var status = job.Status;
            var json = status == "done" ? job.Answer.Result : null;
            var dto = new AiJobDto(
                status,
                job.Kind,
                json is not null && job.Kind == "guide" ? JsonSerializer.Deserialize(json, ContractsJsonContext.Default.GuideDto) : null,
                json is not null && job.Kind == "build" ? JsonSerializer.Deserialize(json, ContractsJsonContext.Default.DesignDto) : null,
                json is not null && job.Kind == "suggest" ? JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ChangesDto) : null,
                json is not null && job.Kind == "ideas" ? JsonSerializer.Deserialize(json, ContractsJsonContext.Default.IdeasDto) : null,
                job.Error,
                json is not null && job.Kind == "chat" ? JsonSerializer.Deserialize(json, ContractsJsonContext.Default.ChatReplyDto) : null);
            return Results.Json(dto, ContractsJsonContext.Default.AiJobDto);
        });

        // A deck list as the app shows it: owned copies, curve, sources, checks; asked for lands, a mana base fills it first. Its lands,
        // basics too, are the player's cards: never changed, only added to when asked.
        app.MapPost("/api/decks/complete", async (CompleteDeckRequest request, ClaimsPrincipal user, IndexHost host, CollectionsService collections, CancellationToken ct) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var (list, error) = request.Cards is { Count: > 0 } ? ParseList(host, request.Cards) : ([], null);
            if (list is null) return error!;
            var (collection, sourceError) = await CollectionAsync(host, request.Text, request.Provider, request.CollectionIds, user, collections, ct);
            if (collection is null) return sourceError!;
            var format = AnalyzeEndpoints.ParseFormat(request.Format);
            var plan = DeckMapper.FromPlan(request.Plan);
            // The deck's colors: the ones picked, and every color its cards need.
            var colors = list.Where(x => !x.Card.IsBasicLand).Aggregate(ParseColors(request.Colors) ?? Color.None, (c, x) => c | x.Card.Identity);
            var lists = new DeckLists(host.Index!, await host.TextsAsync());
            if (request.Lands == true && colors != Color.None) list = lists.WithManaBase(list, colors, collection, format, request.LandCount ?? plan?.Lands ?? 0, plan?.Pace);
            // Copies not owned are the ones to craft, so the checks only count them against the rules, not against a budget.
            var (stats, checks) = lists.Evaluate(list, colors, format, collection, new WildcardBudget(99, 99, 99, 99), plan);
            return Results.Json(DeckMapper.ToDeck(list, colors, stats, checks, collection, plan, DeckMapper.ParseLang(request.Lang)), ContractsJsonContext.Default.DeckDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        // A deck list pasted from MTG Arena (or Moxfield, Archidekt), read the way a collection import reads it; nothing is kept.
        app.MapPost("/api/decks/parse", (ParseDeckRequest request, IndexHost host) =>
        {
            if (!host.IsReady) return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: host.Error);
            var text = request.Text ?? "";
            if (text.Length > AnalyzeEndpoints.MaxTextChars) return Results.Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "too-long");
            var list = TextListParser.ReadDeck(text);
            if (list.Deck.Count == 0) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "empty");
            var found = new CollectionMatcher(host.Index!, host.Sets, host.ArenaIds).Match(list.Deck);
            var cards = found.Cards.OrderBy(o => o.Printings.Min(p => p.Line)).Select(o => new DeckCardDto(o.Card.Name, o.Quantity)).ToList();
            if (cards.Count == 0) return Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "no-cards");
            var sideboard = list.Sideboard
                .Where(r => r.Quantity > 0)
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => new DeckCardDto(g.First().Name, g.Sum(r => r.Quantity)))
                .ToList();
            var unmatched = found.Report.Unmatched.Select(u => new UnmatchedDto(u.Line, u.Name, u.Quantity, u.Suggestion)).ToList();
            return Results.Json(new ParsedDeckDto(list.Name, cards, sideboard, unmatched), ContractsJsonContext.Default.ParsedDeckDto);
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
            deck.PlanJson = changed.PlanJson;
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

        // The conversation about a deck (Ask), kept with the deck and deleted with it; empty until the player asks something.
        app.MapGet("/api/custom-decks/{id:guid}/chat", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!await db.CustomDecks.AnyAsync(d => d.Id == id && d.UserId == userId, ct)) return Results.NotFound();
            var chat = await db.DeckChats.AsNoTracking().FirstOrDefaultAsync(c => c.DeckId == id, ct);
            var messages = chat is null ? [] : JsonSerializer.Deserialize(chat.MessagesJson, ContractsJsonContext.Default.IReadOnlyListChatMessageDto) ?? [];
            return Results.Json(new DeckChatDto(messages), ContractsJsonContext.Default.DeckChatDto);
        });

        app.MapPut("/api/custom-decks/{id:guid}/chat", async (Guid id, DeckChatDto request, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!await db.CustomDecks.AnyAsync(d => d.Id == id && d.UserId == userId, ct)) return Results.NotFound();
            var messages = KeepChat(request.Messages);
            var chat = await db.DeckChats.FirstOrDefaultAsync(c => c.DeckId == id, ct);
            if (messages.Count == 0)
            {
                if (chat is not null) db.DeckChats.Remove(chat);
            }
            else
            {
                if (chat is null) db.DeckChats.Add(chat = new DeckChat { DeckId = id });
                chat.MessagesJson = JsonSerializer.Serialize<IReadOnlyList<ChatMessageDto>>(messages, ContractsJsonContext.Default.IReadOnlyListChatMessageDto);
                chat.UpdatedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(ct);
            return Results.Json(new DeckChatDto(messages), ContractsJsonContext.Default.DeckChatDto);
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        app.MapDelete("/api/custom-decks/{id:guid}/chat", async (Guid id, ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        {
            var userId = CollectionEndpoints.UserId(user);
            if (userId == Guid.Empty) return Results.Unauthorized();
            if (!await db.CustomDecks.AnyAsync(d => d.Id == id && d.UserId == userId, ct)) return Results.NotFound();
            await db.DeckChats.Where(c => c.DeckId == id).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        }).AddEndpointFilter<RequireXhrHeaderFilter>();

        return app;
    }

    /// <summary>
    /// The answer to a Claude question: kept under <paramref name="key"/> (unless <paramref name="refresh"/>), the job answering it now,
    /// or a new one; or why Claude cannot be asked ("unavailable", "signin", "limit").
    /// </summary>
    private static async Task<(string Status, string? Json, string? JobId)> AnswerAsync(string key, string kind, bool refresh, ClaimsPrincipal user, ILanguageModel model,
        AiJobs jobs, ExternalProviders providers, CancellationToken ct, Func<CancellationToken, Task<string>> run)
    {
        if (!refresh && await jobs.CachedAsync(key, ct) is { } cached) return ("ready", cached.Json, null);
        if (jobs.Running(key) is { } running) return ("running", null, running.Id);
        var (userId, refusal) = await MayAskAsync(user, model, jobs, providers, ct);
        if (refusal is not null) return (refusal, null, null);
        return ("running", null, jobs.Start(key, kind, userId, run).Id);
    }

    /// <summary>Who asks, or why Claude cannot be asked: "unavailable", "signin" (the server has sign-in and the user is out) or "limit".</summary>
    private static async Task<(Guid? UserId, string? Refusal)> MayAskAsync(ClaimsPrincipal user, ILanguageModel model, AiJobs jobs, ExternalProviders providers, CancellationToken ct)
    {
        if (!model.Available) return (null, "unavailable");
        var id = CollectionEndpoints.UserId(user);
        if (id == Guid.Empty && providers.Enabled.Count > 0) return (null, "signin");
        Guid? userId = id == Guid.Empty ? null : id;
        return await jobs.UnderLimitAsync(userId, ct) ? (userId, null) : (userId, "limit");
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
            var card = NamedCards.Find(host.Index!, c.Name ?? "");
            if (card is null) return (null, Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "unknown-card: " + c.Name));
            var at = list.FindIndex(x => x.Item1.Id == card.Id);
            if (at >= 0) list[at] = (card, list[at].Item2 + c.Copies);
            else list.Add((card, c.Copies));
        }
        return list.Count == 0 ? (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "cards is empty.")) : (list, null);
    }

    /// <summary>The owned cards of the source (collection text or stored collections); none without a source.</summary>
    private static async Task<(Collection? Collection, IResult? Error)> CollectionAsync(
        IndexHost host, string? text, string? provider, IReadOnlyList<Guid>? collectionIds, ClaimsPrincipal user, CollectionsService collections, CancellationToken ct)
    {
        if (text is null && collectionIds is not { Count: > 0 }) return (new Collection([], new MatchReport()), null);
        var (parsed, error) = await AnalyzeEndpoints.SourceAsync(text, provider, collectionIds, user, collections, ct);
        if (error is not null || parsed is null) return (null, error ?? Results.Problem(statusCode: StatusCodes.Status400BadRequest));
        return (parsed.Error is null ? AnalyzeEndpoints.Match(host, parsed) : new Collection([], new MatchReport()), null);
    }

    /// <summary>The owned cards a deck is built from: the source must be given and hold cards ("no-cards" otherwise).</summary>
    private static async Task<(Collection? Collection, IResult? Error)> SourceCollectionAsync(
        IndexHost host, string? text, string? provider, IReadOnlyList<Guid>? collectionIds, ClaimsPrincipal user, CollectionsService collections, CancellationToken ct)
    {
        if (text is null && collectionIds is not { Count: > 0 })
            return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "text or collectionIds is required."));
        var (collection, error) = await CollectionAsync(host, text, provider, collectionIds, user, collections, ct);
        if (collection is null) return (null, error);
        return collection.Cards.Count == 0 ? (null, Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity, title: "no-cards")) : (collection, null);
    }

    /// <summary>The name, colors, cards, pins and plan of a custom deck as sent, with card names made canonical; or why they cannot be kept.</summary>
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
            cards = list.Select(x => new DeckCardDto(x.Card.Name, x.Copies)).ToList();
        }
        var pinned = (request.Pinned ?? []).Select(host.FindCard).OfType<Card>().Select(c => c.Name).Where(n => cards.Any(c => c.Name == n)).Distinct().ToList();
        var picked = Colors.Parse(colors);
        var format = (request.Format ?? "").Trim().ToLowerInvariant();
        if (format.Length > 0 && AnalyzeEndpoints.ParseFormat(format) is null)
            return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "format is not one this app knows."));
        var plan = DeckMapper.FromPlan(request.Plan);
        return (new CustomDeck
        {
            Name = name,
            Colors = picked == Color.None ? "" : Colors.ToCode(picked),
            Format = format,
            CardsJson = JsonSerializer.Serialize<IReadOnlyList<DeckCardDto>>(cards, ContractsJsonContext.Default.IReadOnlyListDeckCardDto),
            PinnedJson = JsonSerializer.Serialize<IReadOnlyList<string>>(pinned, ContractsJsonContext.Default.IReadOnlyListString),
            PlanJson = plan is null ? null : JsonSerializer.Serialize(DeckMapper.ToPlan(plan), ContractsJsonContext.Default.DeckPlanDto),
        }, null);
    }

    private static CustomDeckDto ToCustom(CustomDeck d) => new(
        d.Id,
        d.Name,
        d.Colors,
        string.IsNullOrEmpty(d.Format) ? null : d.Format,
        JsonSerializer.Deserialize(d.CardsJson, ContractsJsonContext.Default.IReadOnlyListDeckCardDto) ?? [],
        JsonSerializer.Deserialize(d.PinnedJson, ContractsJsonContext.Default.IReadOnlyListString) ?? [],
        d.UpdatedAt,
        string.IsNullOrEmpty(d.PlanJson) ? null : JsonSerializer.Deserialize(d.PlanJson, ContractsJsonContext.Default.DeckPlanDto));

    /// <summary>
    /// A conversation as Claude reads it: the player's and Claude's messages, oldest first, with the changes Claude proposed and whether
    /// the player made each (the prompt shows the newest that fit).
    /// </summary>
    private static List<ChatTurn> Conversation(IReadOnlyList<ChatMessageDto>? messages)
        => (messages ?? []).Where(m => m is { Role: ChatRoles.Player or ChatRoles.Claude })
            .TakeLast(MaxChatMessages)
            .Select(m => new ChatTurn(
                m.Role == ChatRoles.Player,
                Cut(m.Text, MaxChatText),
                (m.Changes ?? []).Take(MaxChanges)
                    .Select((c, i) => new ProposedChange(c.Card?.Name ?? "", c.Copies, (c.Out ?? []).Select(o => (o.Name ?? "", o.Copies)).ToList(), m.Applied?.Contains(i) == true))
                    .Where(p => p.Card.Length > 0)
                    .ToList()))
            .ToList();

    private static string ConversationKey(IEnumerable<ChatTurn> turns)
        => string.Join('\u001e', turns.Select(t => (t.Player ? "player:" : "claude:") + t.Text + "\u001d" + string.Join(';', t.Proposed.Select(ChangeKey))));

    /// <summary>
    /// The earlier rounds of suggestions as Claude reads them, the newest <see cref="MaxRounds"/>, each with the changes that name a card;
    /// or why they cannot be read (a comment too long).
    /// </summary>
    private static (List<SuggestRound>? Rounds, IResult? Error) Rounds(IReadOnlyList<SuggestRoundDto>? rounds)
    {
        var result = new List<SuggestRound>();
        foreach (var r in (rounds ?? []).Where(r => r is not null).TakeLast(MaxRounds))
        {
            var changes = (r.Changes ?? []).Where(c => c is not null).Take(MaxChanges).ToList();
            var comment = (r.Comment ?? "").Trim();
            if (comment.Length > MaxMessageChars || changes.Any(c => (c.Comment ?? "").Trim().Length > MaxRequestChars))
                return (null, Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"comments: at most {MaxRequestChars} characters on a change, {MaxMessageChars} on a round."));
            result.Add(new SuggestRound(
                changes.Select(c => new ProposedChange((c.Card ?? "").Trim(), c.Copies, (c.Out ?? []).Where(o => o is { Copies: > 0 }).Select(o => ((o.Name ?? "").Trim(), o.Copies)).ToList(),
                        c.Made, (c.Comment ?? "").Trim()))
                    .Where(p => p.Card.Length > 0 && p.Copies > 0)
                    .ToList(),
                comment));
        }
        return (result, null);
    }

    /// <summary>The same comments on the same changes are the same revision.</summary>
    private static string RoundsKey(IEnumerable<SuggestRound> rounds)
        => string.Join('\u001e', rounds.Select(r => r.Comment + "\u001d" + string.Join('\u001c', r.Changes.Select(p => ChangeKey(p) + '\u001b' + p.Comment))));

    private static string ChangeKey(ProposedChange p) => $"{p.Copies}x{p.Card}<{string.Join(',', p.Out.Select(o => $"{o.Copies}x{o.Card}"))}{(p.Made ? "+" : "")}";

    /// <summary>The messages of a conversation to keep: the player's and Claude's, the newest that fit, texts cut to sane sizes.</summary>
    private static List<ChatMessageDto> KeepChat(IReadOnlyList<ChatMessageDto>? messages)
    {
        var kept = (messages ?? []).Where(m => m is { Role: ChatRoles.Player or ChatRoles.Claude })
            .TakeLast(MaxChatMessages)
            .Select(m =>
            {
                var changes = m.Changes?.Where(c => c?.Card is not null).Take(MaxChanges).ToList();
                return m with
                {
                    Text = Cut(m.Text, MaxChatText),
                    Changes = changes,
                    Dropped = m.Dropped?.Where(d => d is not null).Take(MaxChanges).Select(d => Cut(d, MaxRequestChars)).ToList(),
                    Deck = m.Deck?.Where(c => c?.Name is not null).Take(MaxListEntries).ToList(),
                    Applied = m.Applied?.Where(i => i >= 0 && i < (changes?.Count ?? 0)).Distinct().ToList(),
                    Job = m.Job is { Length: <= 64 } job ? job : null,
                };
            })
            .ToList();
        while (kept.Count > 0 && JsonSerializer.SerializeToUtf8Bytes<IReadOnlyList<ChatMessageDto>>(kept, ContractsJsonContext.Default.IReadOnlyListChatMessageDto).Length > MaxChatJson)
            kept.RemoveAt(0);
        return kept;
    }

    private static string Cut(string? text, int max) => (text ?? "").Trim() is var t && t.Length > max ? t[..max] : t;

    private static IResult? BadBudget(WildcardsDto? b)
        => b is not null && new[] { b.Common, b.Uncommon, b.Rare, b.Mythic }.Any(n => n is < 0 or > MaxBudgetPerRarity)
            ? Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Budget: 0-{MaxBudgetPerRarity} per rarity.")
            : null;

    private static WildcardBudget Budget(WildcardsDto? b) => b is null ? WildcardBudget.None : new WildcardBudget(b.Common, b.Uncommon, b.Rare, b.Mythic);

    /// <summary>WUBRG letters as colors; null for none (Claude chooses).</summary>
    private static Color? ParseColors(string? code) => Colors.Parse(code) is var c && c != Color.None ? c : null;

    /// <summary>The list in a canonical order: the same cards in any order are the same deck.</summary>
    private static string ListKey(IEnumerable<(Card Card, int Copies)> list)
        => string.Join(',', list.GroupBy(x => x.Card.Id).Select(g => (Id: g.Key, Copies: g.Sum(x => x.Copies))).OrderBy(x => x.Id)
            .Select(x => x.Id.ToString(CultureInfo.InvariantCulture) + "x" + x.Copies.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Every owned card and its copies: another collection is another question.</summary>
    private static string CollectionKey(Collection collection)
        => string.Join(',', collection.CardsById.Select(o => o.Card.Id.ToString(CultureInfo.InvariantCulture) + "x" + o.Quantity.ToString(CultureInfo.InvariantCulture)));

    private static string PlanKey(DeckPlan? plan)
        => plan is null ? "" : JsonSerializer.Serialize(DeckMapper.ToPlan(plan), ContractsJsonContext.Default.DeckPlanDto);

    private static string BudgetKey(WildcardBudget b) => $"{b.Common}/{b.Uncommon}/{b.Rare}/{b.Mythic}";

    private static string ColorsKey(Color? colors) => colors is { } c ? Colors.ToCode(c) : "open";

    private static string FormatKey(Format? format) => format is { } f ? Formats.Key(f) : "any";

    private static IResult Guide(GuideResponse response) => Results.Json(response, ContractsJsonContext.Default.GuideResponse);
}
