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

/// <summary>Claude's reply in a conversation about a deck as answered: its text (cards as [[Card Name]]) and the changes it proposes, not checked yet.</summary>
public sealed record ChatAnswer(string Text, IReadOnlyList<ChangeAnswer> Changes);

/// <summary>A card Claude would craft, by the name it gave.</summary>
public sealed record NamedCraft(string Name, int Copies, string Why);

/// <summary>A deck the collection supports, as Claude proposes it: picking it runs a build of <see cref="Request"/> in <see cref="Colors"/>.</summary>
public sealed record DeckIdea(string Name, Color Colors, string Pace, string Pitch, IReadOnlyList<string> KeyCards, string Request);

/// <summary>
/// The questions behind building, changing and talking about decks: the system prompts, the JSON Schemas of the answers (cards named
/// only by the pool's short ids, so Claude cannot name a card that is not in it), the inputs, and reading the answers. Every question
/// shows the cards' full rules text; the plan and engine Claude writes for a deck come back with later questions about it.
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
        ("changes", ChangeListSchema(ids)),
        ("notes", Schemas.Array(Schemas.Obj(("card", Schemas.AnyId()), ("roles", Schemas.Array(Schemas.Enum(Roles.All))), ("why", Schemas.Str())))))
        .ToJsonString();

    /// <param name="free">Slots the deck has left, for nonland cards when it has no lands yet.</param>
    /// <param name="lands">Lands the deck plays, or will play once its mana base is added.</param>
    /// <param name="rounds">Earlier rounds of suggestions the player commented on, oldest first: the question revises the last one.</param>
    public static string ChangesInput(DeckRequest request, CardPool pool, CardTexts texts, DeckPlan? plan, int free, int lands, bool hasLands, int maxCopies,
        IReadOnlyList<SuggestRound>? rounds = null)
    {
        var sb = new StringBuilder();
        Header(sb, request, colorsFixed: true);
        Slots(sb, pool, free, lands, hasLands);
        sb.Append("Bring in at most ").Append(maxCopies).Append(" copies in all.\n");
        Plan(sb, plan, "The deck has no plan yet: write one from its cards.\n");
        DeckCards(sb, pool, texts, plan);
        var crafts = pool.Cards.Where(c => c.InDeck == 0 && c.Owned == 0).ToList();
        if (crafts.Count > 0)
        {
            sb.Append("\nCards the player could craft:\n");
            foreach (var c in crafts) CardPool.Write(sb, c, texts);
        }
        if (rounds is { Count: > 0 }) Rounds(sb, rounds, pool);
        else sb.Append(free > 0 ? "\nSuggest the next cards." : "\nSuggest the changes.");
        return sb.ToString();
    }

    /// <summary>
    /// The earlier rounds of suggestions with the player's comments on them, the newest that fit <see cref="MaxConversationChars"/>, and
    /// how to revise them.
    /// </summary>
    private static void Rounds(StringBuilder sb, IReadOnlyList<SuggestRound> rounds, CardPool pool)
    {
        var shown = new List<string>();
        var length = 0;
        for (var i = rounds.Count - 1; i >= 0; i--)
        {
            var round = Round(rounds[i], i + 1, pool);
            if (shown.Count > 0 && length + round.Length > MaxConversationChars) break;
            shown.Insert(0, round);
            length += round.Length;
        }
        sb.Append("\nYour earlier suggestions for this deck, oldest first, and the player's comments on them:\n");
        if (shown.Count < rounds.Count) sb.Append('(').Append(rounds.Count - shown.Count).Append(" earlier rounds are left out.)\n");
        foreach (var round in shown) sb.Append(round);
        sb.Append("""

            Revise your suggestions with the player's comments, for the deck as it is now (the changes made are in it):
            - Follow every comment; where comments disagree, the newest wins.
            - Keep the changes of the last round that were not made and have no comment, unless a comment asks otherwise.
            - Change or replace the changes the player commented on as the comments ask; never suggest again a change the player turned down.
            - Return every change to make now: the ones you keep and the new ones.
            """);
    }

    /// <summary>A round of suggestions as Claude reads it back: each change, whether the player made it and their comment on it, then their comment on all of them.</summary>
    private static string Round(SuggestRound round, int number, CardPool pool)
    {
        var sb = new StringBuilder();
        sb.Append("Round ").Append(number).Append(":\n");
        if (round.Changes.Count == 0) sb.Append("- No changes.\n");
        foreach (var p in round.Changes)
        {
            sb.Append("- ").Append(Change(p, pool)).Append(": ").Append(p.Made ? "made." : "not made.");
            if (p.Comment.Length > 0) sb.Append(" The player: \"").Append(Comment(p.Comment, pool)).Append('"');
            sb.Append('\n');
        }
        if (round.Comment.Length > 0) sb.Append("The player on all of them: \"").Append(Comment(round.Comment, pool)).Append("\"\n");
        return sb.ToString();
    }

    /// <summary>A comment of the player on one line, its cards by their ids in the question.</summary>
    private static string Comment(string text, CardPool pool) => Ids(text.ReplaceLineEndings(" ").Trim(), pool);

    public static ChangesAnswer ReadChanges(JsonElement answer, CardPool pool)
    {
        var notes = new List<CardNote>();
        foreach (var item in Schemas.Items(answer, "notes"))
            if (pool.Get(Schemas.Text(item, "card")) is { } card) notes.Add(new CardNote(card.Card.Name, ReadRoles(item), Resolve(Schemas.Text(item, "why"), pool)));
        return new ChangesAnswer(Schemas.Text(answer, "name"), ReadPace(answer), Resolve(Schemas.Text(answer, "plan"), pool), ReadEngine(answer, pool),
            Schemas.Number(answer, "lands"), ReadChangeList(answer, pool), notes);
    }

    // Ask: a conversation about a deck -------------------------------------------------------------------------------------------------

    /// <summary>Part of the cache key of every reply: a new version writes new replies.</summary>
    public const string ChatVersion = "chat-1";

    /// <summary>
    /// Most characters of the earlier messages a question shows (about 6k tokens), or of the earlier rounds of suggestions; older ones are
    /// left out.
    /// </summary>
    public const int MaxConversationChars = 24_000;

    /// <summary>Most characters of one earlier message a question shows.</summary>
    public const int MaxTurnChars = 3_000;

    public static string ChatSystem(Language lang) => $"""
        You are an expert Magic: The Gathering player and deck builder. A player is talking with you about one of their 60-card
        constructed decks for MTG Arena, best of one. The deck comes first in the list ("in deck"), then the player's other cards that may
        join it ("owned"). Every card is listed with its full rules text under a short id (c1, c2, ...): read the text rather than
        recalling the card. A card that is not listed is not in the player's collection.

        Reply to the player's new message, with the conversation so far as its context:
        - Answer what the player asked, about this deck and these cards: name the cards, the turns and the lines of play; no generic
          advice that would fit any deck. Say so when the deck or the cards cannot do what the player wants.
        - Refer to a listed card by its id in double brackets, like [[c3]], anywhere in your text: the app shows the card's name there
          and the player can open it. A card that is not listed (one worth crafting, say) goes by its English name, without brackets.
        - Keep it short: a few sentences, or a few lines starting with "- " when the player asks for several things. Plain text: no
          headings, no bold.

        Changes:
        - Nothing you say changes the deck. The app shows each change you return under your reply, with a button: the player makes it,
          or not.
        - Return changes only when your reply recommends making them now: the player asks for a change, asks what to change, or agrees to
          one you offered. A reply that explains returns none; when a change could help but the player did not ask for one, describe it
          and offer it.
        - Each change brings copies of one card in (add, copies) and takes copies out (remove), or nothing while the deck has free slots.
          Fill the free slots before taking anything out; once the deck is full, every change takes out as many copies as it brings in.
        - Never take out a pinned card: the player chose it. Never more than 4 copies of a card in the deck (1 when restricted); basic
          lands are unlimited.
        - Bring in only listed cards, at most the copies the player owns that the deck does not play yet; basic lands are free.
        - For each change, the roles of the card brought in and why:
        {RolesAndWhy}
        Write the reply and why in {LanguageName(lang)}; card names stay in English.
        """;

    public static string ChatSchema(IReadOnlyList<string> ids) => Schemas.Obj(
        ("reply", Schemas.Str()),
        ("changes", ChangeListSchema(ids)))
        .ToJsonString();

    /// <param name="free">Slots the deck has left, for nonland cards when it has no lands yet.</param>
    /// <param name="lands">Lands the deck plays, or will play once its mana base is added.</param>
    /// <param name="conversation">The earlier messages, oldest first; the newest that fit <see cref="MaxConversationChars"/> are shown.</param>
    public static string ChatInput(DeckRequest request, CardPool pool, CardTexts texts, DeckPlan? plan, int free, int lands, bool hasLands,
        IReadOnlyList<ChatTurn> conversation, string message)
    {
        var sb = new StringBuilder();
        Limits(sb, request, colorsFixed: true);
        Slots(sb, pool, free, lands, hasLands);
        Plan(sb, plan, "The deck has no plan written for it.\n");
        DeckCards(sb, pool, texts, plan);

        var shown = new List<string>();
        var length = 0;
        for (var i = conversation.Count - 1; i >= 0; i--)
        {
            var turn = Turn(conversation[i], pool);
            if (length + turn.Length > MaxConversationChars) break;
            shown.Insert(0, turn);
            length += turn.Length;
        }
        if (shown.Count > 0)
        {
            sb.Append("\nThe conversation so far:\n");
            if (shown.Count < conversation.Count) sb.Append('(').Append(conversation.Count - shown.Count).Append(" earlier messages are left out.)\n");
            foreach (var turn in shown) sb.Append(turn);
        }
        sb.Append("\nThe player's new message, to reply to:\n").Append(Ids(message.Trim(), pool)).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// The reply with its card references made the app's (see <see cref="Linked"/>), and the changes it proposes, their reasons in plain
    /// words.
    /// </summary>
    public static ChatAnswer ReadChat(JsonElement answer, CardPool pool) => new(Linked(Schemas.Text(answer, "reply"), pool), ReadChangeList(answer, pool));

    /// <summary>
    /// Card references in Claude's words as the app shows them: [[c3]], and [[Name]] of a card in the question, become [[Name]], and so does
    /// an id without brackets; brackets around anything else are dropped.
    /// </summary>
    public static string Linked(string text, CardPool pool)
        => RefPattern().Replace(text, m =>
        {
            if (!m.Groups[1].Success) return pool.Get(m.Value) is { } bare ? "[[" + bare.Card.Name + "]]" : m.Value;
            var inner = m.Groups[1].Value.Trim();
            return (pool.Get(inner) ?? pool.Named(inner)) is { } card ? "[[" + card.Card.Name + "]]" : inner;
        }).Trim();

    /// <summary>An earlier message as Claude reads it: who wrote it, its cards by id, and the changes Claude proposed in it.</summary>
    private static string Turn(ChatTurn turn, CardPool pool)
    {
        var text = turn.Text.Trim();
        if (text.Length > MaxTurnChars) text = text[..MaxTurnChars] + "…";
        var sb = new StringBuilder();
        sb.Append(turn.Player ? "Player: " : "You: ").Append(Ids(text, pool)).Append('\n');
        if (turn.Proposed.Count > 0)
            sb.Append("   Changes you proposed: ").Append(string.Join("; ", turn.Proposed.Select(p => $"{Change(p, pool)}, {(p.Made ? "made" : "not made")}"))).Append(".\n");
        return sb.ToString();
    }

    /// <summary>A change proposed earlier, its cards by id: "2 [[c7]] in for 2 [[c3]]".</summary>
    private static string Change(ProposedChange p, CardPool pool)
        => $"{p.Copies} {Ref(p.Card, pool)} in{(p.Out.Count > 0 ? " for " + string.Join(", ", p.Out.Select(o => $"{o.Copies} {Ref(o.Card, pool)}")) : "")}";

    /// <summary>Cards named [[Name]] in the app's words, by their ids in the question; names of cards it does not show lose the brackets.</summary>
    private static string Ids(string text, CardPool pool)
        => BracketPattern().Replace(text, m => pool.Named(m.Groups[1].Value.Trim()) is { } card ? "[[" + card.Id + "]]" : m.Groups[1].Value.Trim());

    private static string Ref(string name, CardPool pool) => pool.Named(name) is { } card ? "[[" + card.Id + "]]" : name;

    [GeneratedRegex(@"\[\[([^\[\]]{1,160})\]\]|\bc\d+\b")]
    private static partial Regex RefPattern();

    [GeneratedRegex(@"\[\[([^\[\]]{1,160})\]\]")]
    private static partial Regex BracketPattern();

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
        Limits(sb, request, colorsFixed);
    }

    /// <summary>The format, the colors and the wildcards a question keeps to.</summary>
    private static void Limits(StringBuilder sb, DeckRequest request, bool colorsFixed)
    {
        sb.Append("Format: ").Append(request.Format is { } f ? Formats.Key(f) + " (every card listed is legal in it)" : "any (no format limits)").Append('\n');
        if (request.Colors is { } colors) sb.Append("Colors: ").Append(Colors.ToCode(colors)).Append(colorsFixed ? " (every card listed is in these colors)\n" : "\n");
        else if (!colorsFixed) sb.Append("Colors: open, choose them\n");
        if (request.Budget.Total > 0) sb.Append("Wildcards to craft with: ").Append(request.Budget).Append('\n');
    }

    /// <summary>How full the deck is: the slots it has free (for nonland cards while it has no lands yet), or that it is full.</summary>
    private static void Slots(StringBuilder sb, CardPool pool, int free, int lands, bool hasLands)
    {
        var copies = pool.Cards.Sum(c => c.InDeck);
        if (free == 0) sb.Append("The deck is full: ").Append(copies).Append(" cards. Every change takes out as many copies as it brings in.\n");
        else if (hasLands) sb.Append("The deck has ").Append(copies).Append(" cards: ").Append(free).Append(" slots are free.\n");
        else sb.Append("The deck has ").Append(copies).Append(" nonland cards and no lands yet; the app adds a mana base of about ").Append(lands)
              .Append(" lands later, so ").Append(free).Append(" slots are free for nonland cards.\n");
    }

    /// <summary>The deck's plan and its engine, or <paramref name="none"/> when it has no plan.</summary>
    private static void Plan(StringBuilder sb, DeckPlan? plan, string none)
    {
        if (plan is null || plan.Plan.Length == 0)
        {
            sb.Append(none);
            return;
        }
        sb.Append("\nThe deck's plan (").Append(plan.Name).Append(", ").Append(plan.Pace).Append("): ").Append(plan.Plan).Append('\n');
        foreach (var p in plan.Engine)
            sb.Append("Engine, ").Append(p.Name).Append(": enablers ").Append(string.Join(", ", p.Enablers)).Append("; payoffs ")
              .Append(string.Join(", ", p.Payoffs)).Append(". ").Append(p.How).Append('\n');
    }

    /// <summary>The deck's cards with their roles in it, then the player's other cards that may join it.</summary>
    private static void DeckCards(StringBuilder sb, CardPool pool, CardTexts texts, DeckPlan? plan)
    {
        sb.Append("\nThe deck (id · copies in deck and owned · name and cost · type · power/toughness, then the rules text):\n");
        foreach (var c in pool.Cards.Where(c => c.InDeck > 0)) WriteDeckCard(sb, c, texts, plan);
        var owned = pool.Cards.Where(c => c.InDeck == 0 && c.Owned > 0).ToList();
        if (owned.Count > 0)
        {
            sb.Append("\nThe player's other cards that may join it:\n");
            foreach (var c in owned) CardPool.Write(sb, c, texts);
        }
    }

    /// <summary>Changes as Claude returns them: a card brought in by id, its copies, the copies taken out for it, its roles and why.</summary>
    private static JsonObject ChangeListSchema(IReadOnlyList<string> ids) => Schemas.Array(Schemas.Obj(
        ("add", Schemas.Id(ids)),
        ("copies", Schemas.Int()),
        ("remove", Schemas.Array(Schemas.Obj(("card", Schemas.AnyId()), ("copies", Schemas.Int())))),
        ("roles", Schemas.Array(Schemas.Enum(Roles.All))),
        ("why", Schemas.Str())));

    private static List<ChangeAnswer> ReadChangeList(JsonElement answer, CardPool pool)
    {
        var changes = new List<ChangeAnswer>();
        foreach (var item in Schemas.Items(answer, "changes"))
        {
            var id = Schemas.Text(item, "add");
            var outs = new List<(PoolCard, int)>();
            foreach (var r in Schemas.Items(item, "remove"))
                if (pool.Get(Schemas.Text(r, "card")) is { } card && Schemas.Number(r, "copies") is > 0 and var n) outs.Add((card, n));
            // A reason is plain words: a card named in brackets or by id is just its name there.
            var why = Linked(Schemas.Text(item, "why"), pool).Replace("[[", "", StringComparison.Ordinal).Replace("]]", "", StringComparison.Ordinal);
            changes.Add(new ChangeAnswer(pool.Get(id), Schemas.Number(item, "copies"), outs, ReadRoles(item), why, id));
        }
        return changes;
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
