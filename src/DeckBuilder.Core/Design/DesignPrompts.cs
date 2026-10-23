using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>A card of Claude's deck: its pool entry, the copies Claude chose, their roles and why.</summary>
public sealed record DesignedCard(PoolCard Pool, int Copies, IReadOnlyList<string> Roles, string Why)
{
    public Card Card => Pool.Card;
}

/// <summary>Claude's deck as answered: only cards of the pool (ids that name none are left out and listed in <see cref="Unknown"/>).</summary>
public sealed record DesignAnswer(string Name, Color Colors, string Pace, string Plan, IReadOnlyList<EnginePackage> Engine, int Lands,
    IReadOnlyList<DesignedCard> Cards, IReadOnlyList<string> Unknown);

/// <summary>One change Claude suggested: copies of a card brought in, copies taken out for it, and why.</summary>
public sealed record ChangeAnswer(PoolCard? In, int Copies, IReadOnlyList<(PoolCard Card, int Copies)> Out, IReadOnlyList<string> Roles, string Why, string InId);

public sealed record ChangesAnswer(string Name, string Pace, string Plan, IReadOnlyList<EnginePackage> Engine, int Lands,
    IReadOnlyList<ChangeAnswer> Changes, IReadOnlyList<CardNote> Notes);

/// <summary>A card Claude would craft, by the name it gave.</summary>
public sealed record NamedCraft(string Name, int Copies, string Why);

/// <summary>A deck the collection supports, as Claude proposes it: picking it runs a build of <see cref="Request"/> in <see cref="Colors"/>.</summary>
public sealed record DeckIdea(string Name, Color Colors, string Pace, string Pitch, IReadOnlyList<string> KeyCards, string Request);

/// <summary>
/// The questions behind building and changing decks: the system prompts, the JSON Schemas of the answers (cards named only by the
/// pool's short ids, so Claude cannot name a card that is not in it), the inputs, and reading the answers. Every question shows the
/// cards' full rules text; the plan and engine Claude writes for a deck come back with later questions about it.
/// </summary>
public static partial class DesignPrompts
{
    /// <summary>Part of the cache key of every answer: a new version writes new answers.</summary>
    public const string Version = "design-1";

    private const string WhatADeckIs = """
        A deck is a plan and an engine, not a pile of cards that share a keyword or a creature type:
        - The plan is how the deck wins.
        - The engine is one to three packages of cards that make each other better. Enablers make something happen (sacrifice creatures,
          fill the graveyard, make tokens, cast cheap spells, gain life, put counters on creatures, ...); payoffs turn it into an advantage
          (damage, cards, a bigger threat, a recursion loop). A payoff belongs only when this deck's enablers trigger it often in a real
          game; a card that only shares a word or a creature type with the others is not part of the engine.
        - Around the engine, every deck needs plays for turns 1 and 2, interaction that suits the plan (removal, counterspells, discard),
          card advantage, and threats that end the game. Strong cards are welcome when they serve the plan.
        """;

    private const string RolesAndWhy = """
          roles, one or more: engine (an enabler or payoff of the engine), threat, interaction (removal, counterspell, discard),
          early (a play for turns 1-2), card-advantage, ramp (mana acceleration or fixing), protection.
          why: one short sentence, at most 100 characters, on what the card does in this deck; name cards by name, never by id.
        """;

    // Build -------------------------------------------------------------------------------------------------------------------------

    public static string BuildSystem(Language lang) => $"""
        You are an expert Magic: The Gathering deck builder. You build a 60-card constructed deck for MTG Arena, best of one, from the
        player's own cards. The cards are listed with their full rules text under short ids (c1, c2, ...): read the text rather than
        recalling the card, and name cards only by these ids.

        {WhatADeckIs}

        Rules:
        - Use only the listed cards, at most the copies the player owns of each, never more than 4 copies of a card (1 when restricted).
        - Play 4 copies of the cards the plan relies on; fewer only for situational or legendary cards, or when fewer are owned.
        - Choose how many lands the deck plays. The app builds the mana base: basic lands (free and unlimited) and the player's lands that
          make two or more of the deck's colors. Pick a nonbasic land yourself only when the plan uses it; it counts toward the lands.
        - The nonland cards' copies add up to exactly 60 minus the lands.
        - Keep it castable: enough plays for turns 1-2, few cards costing 5 or more unless the plan ramps, cards of a second color that
          rarely need two pips of it, a third color only as a light splash.
        - If the cards cannot support the request well, build the closest strong deck and say so in the plan.

        Return:
        - name: a short name for the deck.
        - colors: its colors as WUBRG letters, e.g. "UB".
        - pace: aggro, midrange, control or combo.
        - plan: how the deck wins and how to play it, in two to four sentences.
        - engine: the packages, each with a name, its enablers and its payoffs (ids), and how they work together in one or two sentences.
        - lands: the number of lands.
        - cards: every nonland card of the deck, and any land you picked, with copies, roles and why.
        {RolesAndWhy}
        Write plan, how and why in {LanguageName(lang)}; card names stay in English.
        """;

    public static string BuildSchema(IReadOnlyList<string> ids) => Schemas.Obj(
        ("name", Schemas.Str()),
        ("colors", Schemas.Str()),
        ("pace", Schemas.Enum(Paces.All)),
        ("plan", Schemas.Str()),
        ("engine", EngineSchema()),
        ("lands", Schemas.Int()),
        ("cards", Schemas.Array(Schemas.Obj(("card", Schemas.Id(ids)), ("copies", Schemas.Int()), ("roles", Schemas.Array(Schemas.Enum(Roles.All))), ("why", Schemas.Str())))))
        .ToJsonString();

    public static string BuildInput(DeckRequest request, CardPool pool, CardTexts texts)
    {
        var sb = new StringBuilder();
        Header(sb, request, colorsFixed: request.Colors is not null);
        sb.Append("Basic lands are not listed: they are free.\n\n");
        var spells = pool.Cards.Where(c => !c.Card.IsLand).ToList();
        var lands = pool.Cards.Where(c => c.Card.IsLand).ToList();
        sb.Append("The player's cards (id · copies owned · name and cost · type · power/toughness, then the rules text):\n");
        foreach (var c in spells) CardPool.Write(sb, c, texts);
        if (lands.Count > 0)
        {
            sb.Append("\nNonbasic lands the player owns (the mana base takes those of the deck's colors; pick one only for the plan):\n");
            foreach (var c in lands) CardPool.Write(sb, c, texts);
        }
        sb.Append("\nBuild the deck.");
        return sb.ToString();
    }

    /// <summary>The first question again, with the deck Claude answered, the mana base the app gave it and what the checks found.</summary>
    public static string RevisionInput(string input, DesignAnswer answer, IReadOnlyList<(Card Card, int Copies)> list, Color colors, DeckStats stats,
        IReadOnlyList<DeckCheck> checks)
    {
        var sb = new StringBuilder(input);
        sb.Append("\n\nYour deck: ").Append(answer.Name).Append(" (").Append(Colors.ToCode(colors)).Append(", ").Append(answer.Pace).Append("), ")
          .Append(answer.Lands).Append(" lands.\n");
        foreach (var c in answer.Cards) sb.Append(c.Copies).Append(' ').Append(c.Pool.Id).Append(' ').Append(c.Card.Name).Append('\n');
        var lands = list.Where(x => x.Card.IsLand && answer.Cards.All(c => c.Card.Id != x.Card.Id)).Select(x => $"{x.Copies} {x.Card.Name}");
        sb.Append("The app's mana base: ").Append(string.Join(", ", lands)).Append(". Sources: ")
          .Append(string.Join(", ", Colors.Each(colors).Select(c => $"{Colors.Letter(c)} {stats.Sources[Colors.IndexOf(c)]}"))).Append(".\n");
        sb.Append("Curve (nonland cards by mana value 0/1/2/3/4/5+): ").Append(string.Join('/', stats.Curve)).Append(", average ")
          .Append(DeckChecks.Number(stats.AverageMv)).Append(". Interaction: ").Append(stats.Interaction).Append(" copies; early plays: ")
          .Append(stats.Early).Append(" copies.\n\n");
        sb.Append("The app's checks found:\n");
        foreach (var check in checks) sb.Append("- ").Append(DeckChecks.Describe(check, Language.En)).Append('\n');
        if (answer.Unknown.Count > 0) sb.Append("- These ids name no listed card and were left out: ").Append(string.Join(", ", answer.Unknown)).Append(".\n");
        sb.Append("\nFix what the checks found and return the whole deck again in the same form; keep what works.");
        return sb.ToString();
    }

    public static DesignAnswer ReadDesign(JsonElement answer, CardPool pool)
    {
        var unknown = new List<string>();
        var cards = new List<DesignedCard>();
        foreach (var item in Schemas.Items(answer, "cards"))
        {
            var id = Schemas.Text(item, "card");
            var card = pool.Get(id);
            if (card is null)
            {
                if (id.Length > 0) unknown.Add(id);
                continue;
            }
            var copies = Schemas.Number(item, "copies");
            if (copies <= 0) continue;
            var existing = cards.FindIndex(c => c.Pool.Id == card.Id);
            var designed = new DesignedCard(card, copies, ReadRoles(item), Resolve(Schemas.Text(item, "why"), pool));
            if (existing >= 0) cards[existing] = designed with { Copies = cards[existing].Copies + copies };
            else cards.Add(designed);
        }
        return new DesignAnswer(
            Schemas.Text(answer, "name"),
            Colors.Parse(Schemas.Text(answer, "colors")),
            ReadPace(answer),
            Resolve(Schemas.Text(answer, "plan"), pool),
            ReadEngine(answer, pool),
            Schemas.Number(answer, "lands"),
            cards,
            unknown);
    }

    // Changes: Suggest and Improve ---------------------------------------------------------------------------------------------------

    public static string ChangesSystem(Language lang, bool crafting) => $"""
        You are an expert Magic: The Gathering deck builder helping a player with a 60-card constructed deck for MTG Arena, best of one.
        The deck so far comes first in the list ("in deck"), then the player's other cards that may join it ("owned"){(crafting ? ", then cards the player could craft" : "")}.
        Every card is listed with its full rules text under a short id (c1, c2, ...): read the text rather than recalling the card, and
        name cards only by these ids.

        {WhatADeckIs}

        The changes:
        - Each change brings copies of one card in (add, copies) and takes copies out (remove), or nothing while the deck has free slots.
          Fill the free slots before taking anything out; once the deck is full, every change takes out as many copies as it brings in.
        - Never take out a pinned card. Never more than 4 copies of a card in the deck (1 when restricted); basic lands are unlimited.
        - Bring in at most the copies the player owns that the deck does not play yet{(crafting ? "; beyond those, copies can be crafted (\"craft\" and the rarity): each takes one wildcard of the card's rarity, within the wildcards given" : "")}.
        - Bring in at most the number of copies asked for, in all.
        - First make the engine work (enablers for payoffs short of them, and the reverse), then give the deck what it lacks: plays for
          turns 1-2, interaction, card advantage, a curve that works, mana that casts its spells. Leave alone what works.
        - For each change, the roles of the card brought in and why:
        {RolesAndWhy}
        Also return the deck as it will be after the changes:
        - name, pace, plan, and engine (packages with enablers and payoffs by id, and how): keep the plan given unless the changes alter
          it; when the deck has none, write one from its cards.
        - lands: the number of lands the finished deck plays.
        - notes: only when the deck has no plan yet, the roles and why of each card already in it; otherwise none.
        Write plan, how and why in {LanguageName(lang)}; card names stay in English.
        """;

    public static string ChangesSchema(IReadOnlyList<string> ids) => Schemas.Obj(
        ("name", Schemas.Str()),
        ("pace", Schemas.Enum(Paces.All)),
        ("plan", Schemas.Str()),
        ("engine", EngineSchema()),
        ("lands", Schemas.Int()),
        ("changes", Schemas.Array(Schemas.Obj(
            ("add", Schemas.Id(ids)),
            ("copies", Schemas.Int()),
            ("remove", Schemas.Array(Schemas.Obj(("card", Schemas.AnyId()), ("copies", Schemas.Int())))),
            ("roles", Schemas.Array(Schemas.Enum(Roles.All))),
            ("why", Schemas.Str())))),
        ("notes", Schemas.Array(Schemas.Obj(("card", Schemas.AnyId()), ("roles", Schemas.Array(Schemas.Enum(Roles.All))), ("why", Schemas.Str())))))
        .ToJsonString();

    /// <param name="free">Slots the deck has left, for nonland cards when it has no lands yet.</param>
    /// <param name="lands">Lands the deck plays, or will play once its mana base is added.</param>
    public static string ChangesInput(DeckRequest request, CardPool pool, CardTexts texts, DeckPlan? plan, int free, int lands, bool hasLands, int maxCopies)
    {
        var sb = new StringBuilder();
        Header(sb, request, colorsFixed: true);
        var inDeck = pool.Cards.Where(c => c.InDeck > 0).ToList();
        var copies = inDeck.Sum(c => c.InDeck);
        if (free == 0) sb.Append("The deck is full: ").Append(copies).Append(" cards. Every change takes out as many copies as it brings in.\n");
        else if (hasLands) sb.Append("The deck has ").Append(copies).Append(" cards: ").Append(free).Append(" slots are free.\n");
        else sb.Append("The deck has ").Append(copies).Append(" nonland cards and no lands yet; the app adds a mana base of about ").Append(lands)
              .Append(" lands later, so ").Append(free).Append(" slots are free for nonland cards.\n");
        sb.Append("Bring in at most ").Append(maxCopies).Append(" copies in all.\n");
        if (plan is null || plan.Plan.Length == 0) sb.Append("The deck has no plan yet: write one from its cards.\n");
        else
        {
            sb.Append("\nThe deck's plan (").Append(plan.Name).Append(", ").Append(plan.Pace).Append("): ").Append(plan.Plan).Append('\n');
            foreach (var p in plan.Engine)
                sb.Append("Engine, ").Append(p.Name).Append(": enablers ").Append(string.Join(", ", p.Enablers)).Append("; payoffs ")
                  .Append(string.Join(", ", p.Payoffs)).Append(". ").Append(p.How).Append('\n');
        }
        sb.Append("\nThe deck (id · copies in deck and owned · name and cost · type · power/toughness, then the rules text):\n");
        foreach (var c in inDeck) WriteDeckCard(sb, c, texts, plan);
        var owned = pool.Cards.Where(c => c.InDeck == 0 && c.Owned > 0).ToList();
        if (owned.Count > 0)
        {
            sb.Append("\nThe player's other cards that may join it:\n");
            foreach (var c in owned) CardPool.Write(sb, c, texts);
        }
        var crafts = pool.Cards.Where(c => c.InDeck == 0 && c.Owned == 0).ToList();
        if (crafts.Count > 0)
        {
            sb.Append("\nCards the player could craft:\n");
            foreach (var c in crafts) CardPool.Write(sb, c, texts);
        }
        sb.Append(free > 0 ? "\nSuggest the next cards." : "\nSuggest the changes.");
        return sb.ToString();
    }

    public static ChangesAnswer ReadChanges(JsonElement answer, CardPool pool)
    {
        var changes = new List<ChangeAnswer>();
        foreach (var item in Schemas.Items(answer, "changes"))
        {
            var id = Schemas.Text(item, "add");
            var outs = new List<(PoolCard, int)>();
            foreach (var r in Schemas.Items(item, "remove"))
                if (pool.Get(Schemas.Text(r, "card")) is { } card && Schemas.Number(r, "copies") is > 0 and var n) outs.Add((card, n));
            changes.Add(new ChangeAnswer(pool.Get(id), Schemas.Number(item, "copies"), outs, ReadRoles(item), Resolve(Schemas.Text(item, "why"), pool), id));
        }
        var notes = new List<CardNote>();
        foreach (var item in Schemas.Items(answer, "notes"))
            if (pool.Get(Schemas.Text(item, "card")) is { } card) notes.Add(new CardNote(card.Card.Name, ReadRoles(item), Resolve(Schemas.Text(item, "why"), pool)));
        return new ChangesAnswer(Schemas.Text(answer, "name"), ReadPace(answer), Resolve(Schemas.Text(answer, "plan"), pool), ReadEngine(answer, pool),
            Schemas.Number(answer, "lands"), changes, notes);
    }

    // Crafts named by Claude, for formats with too many cards to list ---------------------------------------------------------------

    public static string NamedCraftsSystem(Language lang) => $"""
        You are an expert Magic: The Gathering deck builder. A player can craft cards they do not own on MTG Arena with wildcards: one
        wildcard of the card's rarity per copy. Name the cards you would craft to make this 60-card deck (best of one) better: real cards
        on MTG Arena, legal in the format, in the deck's colors, that serve its plan, within the wildcards given. Use exact English card
        names. Name at most 15 cards, the best first, each with the copies to craft and why (one short sentence on what it would do in
        this deck). The app checks every name against the card data, then shows you the cards' rules text to decide on the changes.
        Write why in {LanguageName(lang)}.
        """;

    public static string NamedCraftsSchema() => Schemas.Obj(
        ("cards", Schemas.Array(Schemas.Obj(("name", Schemas.Str()), ("copies", Schemas.Int()), ("why", Schemas.Str())))))
        .ToJsonString();

    public static string NamedCraftsInput(DeckRequest request, CardPool deck, CardTexts texts, DeckPlan? plan)
    {
        var sb = new StringBuilder();
        Header(sb, request, colorsFixed: true);
        if (plan is { Plan.Length: > 0 }) sb.Append("The deck's plan: ").Append(plan.Plan).Append('\n');
        sb.Append("\nThe deck:\n");
        foreach (var c in deck.Cards.Where(c => c.InDeck > 0)) WriteDeckCard(sb, c, texts, plan);
        sb.Append("\nName the cards to craft.");
        return sb.ToString();
    }

    public static List<NamedCraft> ReadNamedCrafts(JsonElement answer)
        => Schemas.Items(answer, "cards")
            .Select(i => new NamedCraft(Schemas.Text(i, "name"), Math.Clamp(Schemas.Number(i, "copies"), 1, 4), Schemas.Text(i, "why")))
            .Where(c => c.Name.Length > 0)
            .Take(20)
            .ToList();

    // Ideas: what can I build? --------------------------------------------------------------------------------------------------------

    public static string IdeasSystem(Language lang) => $"""
        You are an expert Magic: The Gathering deck builder. A player asks which decks they can build from their collection for MTG Arena,
        best of one. Their cards are listed with their full rules text under short ids (c1, c2, ...) and the copies they own.

        Propose 6 to 10 decks the collection supports well: different plans and a spread of colors, each with a real engine (enablers and
        payoffs that work together, not cards that merely share a keyword or a creature type) and what every deck needs around it (plays
        for turns 1-2, interaction, threats). Count the copies: a deck needs about 36 nonland cards, so the collection must hold enough
        playables in its colors. Best ideas first.

        For each deck:
        - name: a short deck name.
        - colors: WUBRG letters, e.g. "BR".
        - pace: aggro, midrange, control or combo.
        - pitch: one or two sentences on the plan and the engine, naming the key cards by name.
        - keyCards: 3 to 6 ids of the cards it is built around.
        - request: one line asking the deck builder for this deck, naming the plan and the key cards by name.
        Write pitch and request in {LanguageName(lang)}; card names stay in English.
        """;

    public static string IdeasSchema(IReadOnlyList<string> ids) => Schemas.Obj(
        ("ideas", Schemas.Array(Schemas.Obj(
            ("name", Schemas.Str()),
            ("colors", Schemas.Str()),
            ("pace", Schemas.Enum(Paces.All)),
            ("pitch", Schemas.Str()),
            ("keyCards", Schemas.Array(Schemas.Id(ids))),
            ("request", Schemas.Str())))))
        .ToJsonString();

    public static string IdeasInput(DeckRequest request, CardPool pool, CardTexts texts)
    {
        var sb = new StringBuilder();
        Header(sb, request with { Text = "" }, colorsFixed: request.Colors is not null);
        sb.Append("\nThe player's cards (id · copies owned · name and cost · type · power/toughness, then the rules text):\n");
        foreach (var c in pool.Cards) CardPool.Write(sb, c, texts);
        sb.Append("\nPropose the decks.");
        return sb.ToString();
    }

    public static List<DeckIdea> ReadIdeas(JsonElement answer, CardPool pool)
        => Schemas.Items(answer, "ideas")
            .Select(i => new DeckIdea(
                Schemas.Text(i, "name"),
                Colors.Parse(Schemas.Text(i, "colors")),
                Paces.All.Contains(Schemas.Text(i, "pace")) ? Schemas.Text(i, "pace") : Paces.Midrange,
                Resolve(Schemas.Text(i, "pitch"), pool),
                Schemas.Strings(i, "keyCards").Select(pool.Get).OfType<PoolCard>().Select(c => c.Card.Name).Distinct().ToList(),
                Resolve(Schemas.Text(i, "request"), pool)))
            .Where(i => i.Name.Length > 0 && i.Request.Length > 0)
            .Take(10)
            .ToList();

    // Shared ---------------------------------------------------------------------------------------------------------------------------

    private static void Header(StringBuilder sb, DeckRequest request, bool colorsFixed)
    {
        var text = request.Text.Trim();
        sb.Append("Request: ").Append(text.Length > 0 ? text : "(none: the strongest deck these cards make)").Append('\n');
        sb.Append("Format: ").Append(request.Format is { } f ? Formats.Key(f) + " (every card listed is legal in it)" : "any (no format limits)").Append('\n');
        if (request.Colors is { } colors) sb.Append("Colors: ").Append(Colors.ToCode(colors)).Append(colorsFixed ? " (every card listed is in these colors)\n" : "\n");
        else if (!colorsFixed) sb.Append("Colors: open, choose them\n");
        if (request.Budget.Total > 0) sb.Append("Wildcards to craft with: ").Append(request.Budget).Append('\n');
    }

    /// <summary>A deck card with its role and reason from the plan, when it has them.</summary>
    private static void WriteDeckCard(StringBuilder sb, PoolCard c, CardTexts texts, DeckPlan? plan)
    {
        if (c.Card.IsBasicLand)
        {
            sb.Append(c.Id).Append(" · ").Append(c.InDeck).Append(" in deck, basic land (any number) · ").Append(c.Card.Name).Append('\n');
            return;
        }
        CardPool.Write(sb, c, texts);
        if (plan?.NoteOf(c.Card.Name) is { } note && note.Why.Length > 0)
            sb.Append("   In the deck: ").Append(string.Join(", ", note.Roles)).Append(note.Roles.Count > 0 ? "; " : "").Append(note.Why).Append('\n');
    }

    private static JsonObject EngineSchema() => Schemas.Array(Schemas.Obj(
        ("name", Schemas.Str()),
        ("enablers", Schemas.Array(Schemas.AnyId())),
        ("payoffs", Schemas.Array(Schemas.AnyId())),
        ("how", Schemas.Str())));

    private static List<EnginePackage> ReadEngine(JsonElement answer, CardPool pool)
        => Schemas.Items(answer, "engine")
            .Select(p => new EnginePackage(
                Schemas.Text(p, "name"),
                Names(Schemas.Strings(p, "enablers"), pool),
                Names(Schemas.Strings(p, "payoffs"), pool),
                Resolve(Schemas.Text(p, "how"), pool)))
            .Where(p => p.Enablers.Count + p.Payoffs.Count > 0)
            .ToList();

    private static List<string> Names(IEnumerable<string> ids, CardPool pool)
        => ids.Select(pool.Get).OfType<PoolCard>().Select(c => c.Card.Name).Distinct().ToList();

    private static List<string> ReadRoles(JsonElement item) => Schemas.Strings(item, "roles").Where(Roles.All.Contains).Distinct().ToList();

    private static string ReadPace(JsonElement answer)
        => Schemas.Text(answer, "pace") is var pace && Paces.All.Contains(pace) ? pace : Paces.Midrange;

    /// <summary>Card ids that slipped into Claude's words ("c12") become the cards' names.</summary>
    public static string Resolve(string text, CardPool pool)
        => IdPattern().Replace(text, m => pool.Get(m.Value)?.Card.Name ?? m.Value);

    public static string LanguageName(Language lang) => lang == Language.Pl ? "Polish" : "English";

    [GeneratedRegex(@"\bc\d+\b")]
    private static partial Regex IdPattern();
}
