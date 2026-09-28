using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Improve;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Reporting;

namespace DeckBuilder.Api.Ai;

/// <summary>
/// A deck as Claude reads it: every card with its rules text and its links, under a short id ("c3") that Claude uses to name it.
/// Names in answers always come from these ids, so Claude cannot name a card the deck does not have.
/// </summary>
public sealed class DeckBrief
{
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    private DeckBrief(string text, IReadOnlyList<string> ids, Dictionary<string, string> names)
    {
        Text = text;
        Ids = ids;
        _names = names;
    }

    public string Text { get; }

    /// <summary>Ids of the spells and nonbasic lands, in list order.</summary>
    public IReadOnlyList<string> Ids { get; }

    public string? NameOf(string id) => _names.GetValueOrDefault(id);

    public IEnumerable<string> Names => _names.Values;

    public static DeckBrief Of(Deck deck, CardIndex index, CardTexts texts, Format? format)
    {
        var sb = new StringBuilder();
        var unit = deck.Unit;
        sb.Append("Deck: ").Append(unit.Archetype.Name.En).Append(" (").Append(unit.ColorCode).Append(") — ").Append(unit.Archetype.Description.En).Append('\n');
        sb.Append("Format: ").Append(format is { } f ? Formats.Key(f) : "any MTG Arena format").Append(", 60 cards, best of one.\n");
        var summary = Texts.DeckSummary(deck, index, Language.En);
        if (summary.Length > 0) sb.Append("Built from: ").Append(summary).Append('\n');
        sb.Append("Synergy ").Append(Number(deck.Synergy)).Append("/100: each nonland card works with ").Append(Number(deck.LinksPerCard)).Append(" others on average.\n");
        sb.Append("Curve (spells by mana value 0/1/2/3/4/5+): ").Append(string.Join('/', deck.Curve)).Append(", average mana value ").Append(Number(deck.AverageMv)).Append(".\n");
        sb.Append("Lands: ").Append(deck.LandCount);
        var basics = Colors.Wubrg.Where(c => deck.Basics.GetValueOrDefault(c) > 0).Select(c => $"{deck.Basics[c]} {Colors.BasicLandName(c)}").ToList();
        if (basics.Count > 0) sb.Append(" (").Append(string.Join(", ", basics)).Append(" and the nonbasic lands below)");
        sb.Append("; mana sources ").Append(string.Join(", ", Colors.Each(unit.Colors).Select(c => $"{Colors.Letter(c)} {deck.SourcesFor(c)}"))).Append(".\n\n");

        var ids = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        sb.Append("Cards (id · copies · name · cost · type · what it works with in this deck):\n");
        foreach (var e in deck.Spells.Concat(deck.NonbasicLands))
        {
            var id = "c" + (ids.Count + 1).ToString(CultureInfo.InvariantCulture);
            ids.Add(id);
            names[id] = e.Card.Name;
            sb.Append(id).Append(" · ").Append(e.Copies).Append("× ");
            AppendCard(sb, e.Card, texts);
            var links = Texts.Links(e, index, Language.En);
            sb.Append("   Works with: ").Append(links.Length > 0 ? links : "no theme links").Append('\n');
        }
        return new DeckBrief(sb.ToString(), ids, names);
    }

    /// <summary>"Name {cost} · type · P/T" and the rules text on the next line.</summary>
    public static void AppendCard(StringBuilder sb, Card card, CardTexts texts)
    {
        sb.Append(card.Name);
        if (card.ManaCostText.Length > 0) sb.Append(' ').Append(card.ManaCostText);
        sb.Append(" · ").Append(card.TypeLine);
        if (card.Power == -2 || card.Toughness == -2) sb.Append(" · */*");
        else if (card.Power >= 0) sb.Append(" · ").Append(card.Power).Append('/').Append(card.Toughness);
        sb.Append('\n');
        var text = texts.Get(card.Id).Replace("\n", " / ", StringComparison.Ordinal);
        if (text.Length > 0) sb.Append("   Text: ").Append(text).Append('\n');
    }

    private static string Number(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>Claude's guide to playing a deck: the question, the answer's JSON Schema, and reading the answer.</summary>
public static class GuidePrompt
{
    /// <summary>Part of the cache key: a new prompt writes new guides.</summary>
    public const string Version = "guide-1";

    public static string System(Language lang) => $"""
        You are an expert Magic: The Gathering player and coach. You explain to a player how to play a 60-card constructed deck on MTG Arena
        (best of one) that the app built from the player's own collection around one theme: the cards are in it for the other cards they
        work with (members of a theme and the payoffs that reward them).

        Use only the cards listed and read their rules text as given; do not assume cards or rules text that are not there.
        Refer to a card by its id in double brackets, like [[c3]], anywhere in your text; the app shows the card's name there.
        Be concrete: name the cards, the turns and the lines of play. No generic advice that would fit any deck.
        Keep it short: every text is one or two sentences.

        Return:
        - plan: how the deck wins, in two or three sentences.
        - pace: aggro, midrange, control or combo.
        - keyCards: the 3 to 5 cards that matter most, each with how to use it.
        - synergies: 2 to 4 combinations of two or three cards from the list that work together, and what they do together.
        - keep: 2 or 3 things an opening hand needs to be a keep. mulligan: 1 to 3 hands to send back.
        - turns: three stages, when = "Turns 1-2", "Turns 3-4" and "Turn 5+": what to do in each.
        - tips: 3 to 5 sequencing tips and rules details from the card text that are easy to miss.
        - watchOut: 2 or 3 weaknesses of the deck and how to play around them.

        Write every text in {LanguageName(lang)}; card names stay in English.
        """;

    public static string Schema(IReadOnlyList<string> ids)
    {
        var card = Enum(ids);
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["plan"] = Str(),
                ["pace"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("aggro", "midrange", "control", "combo") },
                ["keyCards"] = Array(Obj(("card", card.DeepClone()), ("text", Str()))),
                ["synergies"] = Array(Obj(("cards", Array(card.DeepClone())), ("text", Str()))),
                ["keep"] = Array(Str()),
                ["mulligan"] = Array(Str()),
                ["turns"] = Array(Obj(("when", Str()), ("text", Str()))),
                ["tips"] = Array(Str()),
                ["watchOut"] = Array(Str()),
            },
            ["required"] = new JsonArray("plan", "pace", "keyCards", "synergies", "keep", "mulligan", "turns", "tips", "watchOut"),
            ["additionalProperties"] = false,
        };
        return schema.ToJsonString();
    }

    public static string Input(DeckBrief brief) => brief.Text + "\nWrite the guide to this deck.";

    /// <summary>The guide with card ids turned into names (texts say [[Card Name]]); ids Claude made up are dropped.</summary>
    public static GuideDto Read(JsonElement answer, DeckBrief brief, DateTime createdAt)
    {
        string Text(JsonElement e) => CardRefs.Resolve(e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "", brief);
        IEnumerable<JsonElement> Items(string name) => answer.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];
        string Prop(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? Text(v) : "";

        var keyCards = Items("keyCards")
            .Select(k => (Name: k.TryGetProperty("card", out var c) ? brief.NameOf(c.GetString() ?? "") : null, Text: Prop(k, "text")))
            .Where(k => k.Name is not null && k.Text.Length > 0)
            .Select(k => new GuideCardDto(k.Name!, k.Text))
            .ToList();
        var synergies = Items("synergies")
            .Select(s => new GuideSynergyDto(
                (s.TryGetProperty("cards", out var cards) && cards.ValueKind == JsonValueKind.Array ? cards.EnumerateArray() : Enumerable.Empty<JsonElement>())
                    .Select(c => brief.NameOf(c.GetString() ?? "")).OfType<string>().Distinct().ToList(),
                Prop(s, "text")))
            .Where(s => s.Cards.Count > 0 && s.Text.Length > 0)
            .ToList();
        return new GuideDto(
            answer.TryGetProperty("plan", out var plan) ? Text(plan) : "",
            answer.TryGetProperty("pace", out var pace) ? pace.GetString() ?? "" : "",
            keyCards,
            synergies,
            Items("keep").Select(Text).Where(t => t.Length > 0).ToList(),
            Items("mulligan").Select(Text).Where(t => t.Length > 0).ToList(),
            Items("turns").Select(t => new GuideTurnDto(Prop(t, "when"), Prop(t, "text"))).Where(t => t.Text.Length > 0).ToList(),
            Items("tips").Select(Text).Where(t => t.Length > 0).ToList(),
            Items("watchOut").Select(Text).Where(t => t.Length > 0).ToList(),
            createdAt);
    }

    internal static string LanguageName(Language lang) => lang == Language.Pl ? "Polish" : "English";

    internal static JsonObject Str() => new() { ["type"] = "string" };

    /// <summary>A string out of <paramref name="values"/>; any string when there are none (an empty enum is no valid schema).</summary>
    internal static JsonObject Enum(IEnumerable<string> values)
    {
        var list = values.Select(v => (JsonNode)v).ToArray();
        return list.Length == 0 ? Str() : new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(list) };
    }

    internal static JsonObject Array(JsonNode items) => new() { ["type"] = "array", ["items"] = items };

    internal static JsonObject Obj(params (string Name, JsonNode Schema)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, schema) in properties) props[name] = schema;
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(properties.Select(p => (JsonNode)p.Name).ToArray()),
            ["additionalProperties"] = false,
        };
    }
}

/// <summary>Claude's review of the engine's additions: which to make, which deck cards to keep, why, and which links do little in play.</summary>
public static class ReviewPrompt
{
    public const string Version = "review-2";

    public static string System(Language lang) => $"""
        You are an expert Magic: The Gathering deck builder reviewing upgrades to a 60-card constructed deck on MTG Arena (best of one).
        The deck is built around synergy: its cards are in it for the other cards they work with (members of a theme and the payoffs
        that reward them). The app's engine found the additions listed; each one adds links between the deck's cards, measured from
        card data, and replaces the copies of the deck that work with the fewest cards (the engine picks those cuts, keeping the deck's
        minimums of creatures, removal and theme cards). Your job is to choose the additions that make the deck play better, protect
        cards the engine should not cut, and say why in words a player understands.

        Rules:
        - picks: additions by id, best first. Stay within the change limit and the wildcard budget given; "owned" costs nothing.
        - keep: ids of deck cards the engine must not cut (for example the deck's key removal, card advantage or its best threats),
          at most 6. Cards with few links are cut first, so protect the ones the deck needs anyway.
        - Prefer links that are real in play: a payoff that triggers often in this deck, a member the payoffs care about.
        - flags: additions whose link looks real in the data but does little in play (a payoff for a condition the deck rarely meets,
          a card the deck cannot cast on time), with why.
        - Mind the curve: do not fill the deck with expensive cards.
        - Mana additions replace basic lands with lands of the deck's colors; pick them when the budget allows and the mana needs it.
        - why: one short sentence, at most 120 characters, on what the card does in this deck. Name cards by name, not by id.
        - summary: two sentences on what the chosen additions change, naming cards by name.

        Write summary and every why in {GuidePrompt.LanguageName(lang)}; card names stay in English.
        """;

    public static string Schema(IReadOnlyList<string> additionIds, IReadOnlyList<string> cardIds)
    {
        var id = GuidePrompt.Enum(additionIds);
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["summary"] = GuidePrompt.Str(),
                ["picks"] = GuidePrompt.Array(GuidePrompt.Obj(("addition", id.DeepClone()), ("why", GuidePrompt.Str()))),
                ["keep"] = GuidePrompt.Array(GuidePrompt.Enum(cardIds)),
                ["flags"] = GuidePrompt.Array(GuidePrompt.Obj(("addition", id.DeepClone()), ("why", GuidePrompt.Str()))),
            },
            ["required"] = new JsonArray("summary", "picks", "keep", "flags"),
            ["additionalProperties"] = false,
        }.ToJsonString();
    }

    public static string Input(DeckBrief brief, IReadOnlyList<Addition> menu, ImproveOptions options, CardIndex index, CardTexts texts)
    {
        var sb = new StringBuilder(brief.Text);
        var b = options.Budget;
        sb.Append("\nChange limit: ").Append(options.MaxChanges).Append(" card copies in total. Wildcard budget: ")
          .Append(b.Common).Append(" common, ").Append(b.Uncommon).Append(" uncommon, ").Append(b.Rare).Append(" rare, ").Append(b.Mythic).Append(" mythic.\n\n");

        var idOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in brief.Ids) idOf[brief.NameOf(id)!] = id;
        string Named(Card card) => idOf.TryGetValue(card.Name, out var id) ? $"{card.Name} [{id}]" : card.Name;

        sb.Append("Additions (id · change · cost · effect · what the engine would cut for it alone):\n");
        foreach (var a in menu)
        {
            sb.Append(a.Id).Append(" · +").Append(a.Copies).Append(' ').Append(Named(a.Card))
              .Append(" · ").Append(a.Craft == 0 ? "owned" : $"craft {a.Craft} {a.CraftRarity.ToString().ToLowerInvariant()}");
            if (a.Kind == SwapKind.Synergy)
            {
                sb.Append(" · synergy ").Append(a.SynergyGain.ToString("+0.0;-0.0", CultureInfo.InvariantCulture))
                  .Append(" · works with ").Append(a.Links).Append(" cards (").Append(Texts.Links(a.LinkThemes, index, Language.En)).Append(')');
            }
            else
            {
                sb.Append(" · +").Append(a.SourceGain).Append(" mana sources").Append(a.Tapped ? " · enters tapped" : "");
            }
            sb.Append(" · cuts ").Append(string.Join(", ", a.Cuts.Select(c => $"{c.Copies} {Named(c.Card)}"))).Append('\n');
        }

        var newCards = menu.Select(a => a.Card).Where(c => !idOf.ContainsKey(c.Name)).DistinctBy(c => c.Id).ToList();
        if (newCards.Count > 0)
        {
            sb.Append("\nNew cards:\n");
            foreach (var card in newCards) DeckBrief.AppendCard(sb, card, texts);
        }
        sb.Append("\nChoose the additions to make and the cards to keep.");
        return sb.ToString();
    }

    public sealed record Answer(string Summary, List<(Addition Addition, string Why)> Picks, List<string> Keep, List<(Addition Addition, string Why)> Flags);

    /// <summary>Claude's picks in its order, the cards to keep (names) and its flags; unknown ids are dropped.</summary>
    public static Answer Read(JsonElement answer, IReadOnlyList<Addition> menu, DeckBrief brief)
    {
        var byId = menu.ToDictionary(a => a.Id, StringComparer.Ordinal);
        List<(Addition, string)> List(string name)
        {
            var list = new List<(Addition, string)>();
            if (!answer.TryGetProperty(name, out var items) || items.ValueKind != JsonValueKind.Array) return list;
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("addition", out var id) || !byId.TryGetValue(id.GetString() ?? "", out var addition)) continue;
                var why = item.TryGetProperty("why", out var w) ? CardRefs.Resolve(w.GetString() ?? "", brief) : "";
                if (list.All(x => x.Item1.Id != addition.Id)) list.Add((addition, why));
            }
            return list;
        }
        var keep = new List<string>();
        if (answer.TryGetProperty("keep", out var k) && k.ValueKind == JsonValueKind.Array)
            foreach (var id in k.EnumerateArray())
                if (brief.NameOf(id.GetString() ?? "") is { } name && !keep.Contains(name)) keep.Add(name);
        var summary = answer.TryGetProperty("summary", out var s) ? CardRefs.Resolve(s.GetString() ?? "", brief) : "";
        return new Answer(summary, List("picks"), keep, List("flags"));
    }
}

/// <summary>
/// Claude helping to build a deck card by card: the next cards for the deck so far, from the engine's list (by id) and, as the
/// engine only knows the links card data records, cards Claude names itself (checked against the card data before they count).
/// </summary>
public static class BuildPrompt
{
    public const string Version = "build-2";

    /// <summary>Most cards Claude may name on top of the engine's list.</summary>
    public const int MaxNamed = 12;

    public static string System(Language lang) => $"""
        You are an expert Magic: The Gathering deck builder helping a player build a 60-card constructed deck on MTG Arena (best of one)
        from nothing, around cards they chose. The deck so far is listed; the app adds the lands itself, the player picks the spells.
        Suggest the next spells: first cards that make the player's chosen cards work (the engine lists cards that work with the deck
        by card data), then what the deck needs to function: early plays, removal and interaction, card advantage, a sensible curve.

        Rules:
        - picks: cards from the engine's list, by id, best first.
        - named: other real cards you know work here, by exact English card name, with copies (1-4) and why. They must be in the deck's
          colors, legal in the format and on MTG Arena; the app checks every name and drops the ones that are not. Prefer cards the
          player owns (listed) when they do the job; the budget limits how many copies of cards the player does not own can come in.
        - Stay within the number of cards to add. Do not suggest cards already in the deck unless adding copies (say so in why).
        - keep: ids of deck cards that must never be cut when the deck is full.
        - flags: listed cards whose link looks real in the data but does little in play, with why.
        - why: one short sentence, at most 120 characters, on what the card does in this deck. Name cards by name, not by id.
        - summary: two sentences on where the deck is going and what it still needs, naming cards by name.

        Write summary and every why in {GuidePrompt.LanguageName(lang)}; card names stay in English.
        """;

    public static string Schema(IReadOnlyList<string> additionIds, IReadOnlyList<string> cardIds)
    {
        var id = GuidePrompt.Enum(additionIds);
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["summary"] = GuidePrompt.Str(),
                ["picks"] = GuidePrompt.Array(GuidePrompt.Obj(("addition", id.DeepClone()), ("why", GuidePrompt.Str()))),
                ["named"] = GuidePrompt.Array(GuidePrompt.Obj(("name", GuidePrompt.Str()), ("copies", new JsonObject { ["type"] = "integer" }), ("why", GuidePrompt.Str()))),
                ["keep"] = GuidePrompt.Array(GuidePrompt.Enum(cardIds)),
                ["flags"] = GuidePrompt.Array(GuidePrompt.Obj(("addition", id.DeepClone()), ("why", GuidePrompt.Str()))),
            },
            ["required"] = new JsonArray("summary", "picks", "named", "keep", "flags"),
            ["additionalProperties"] = false,
        }.ToJsonString();
    }

    public static string Input(DeckBrief brief, int free, IReadOnlyList<string> pinned, IReadOnlyList<Addition> menu, ImproveOptions options,
        IReadOnlyList<(Card Card, int Copies)> owned, CardIndex index, CardTexts texts)
    {
        var sb = new StringBuilder(brief.Text);
        if (pinned.Count > 0) sb.Append("\nThe player's chosen cards: ").Append(string.Join(", ", pinned)).Append(".\n");
        sb.Append('\n').Append(free > 0 ? $"{free} spell slots are free. " : "The deck is full: every card added replaces the copies working with the fewest cards. ");
        var b = options.Budget;
        sb.Append("Add at most ").Append(options.MaxChanges).Append(" card copies. Wildcard budget for cards the player does not own: ")
          .Append(b.Common).Append(" common, ").Append(b.Uncommon).Append(" uncommon, ").Append(b.Rare).Append(" rare, ").Append(b.Mythic).Append(" mythic.\n");

        if (menu.Count > 0)
        {
            sb.Append("\nThe engine's list (id · card · cost · what it works with):\n");
            foreach (var a in menu)
            {
                sb.Append(a.Id).Append(" · +").Append(a.Copies).Append(' ').Append(a.Card.Name)
                  .Append(" · ").Append(a.Craft == 0 ? "owned" : $"craft {a.Craft} {a.CraftRarity.ToString().ToLowerInvariant()}")
                  .Append(" · works with ").Append(a.Links).Append(" cards (").Append(Texts.Links(a.LinkThemes, index, Language.En)).Append(")\n");
            }
            sb.Append("\nCards on the engine's list:\n");
            foreach (var card in menu.Select(a => a.Card).DistinctBy(c => c.Id)) DeckBrief.AppendCard(sb, card, texts);
        }
        if (owned.Count > 0)
        {
            sb.Append("\nSpells the player owns in these colors and not in the deck (name × copies):\n");
            sb.Append(string.Join("; ", owned.Select(o => $"{o.Card.Name} × {o.Copies}"))).Append('\n');
        }
        sb.Append("\nSuggest the next cards.");
        return sb.ToString();
    }

    public sealed record Named(string Name, int Copies, string Why);

    public sealed record Answer(string Summary, List<(Addition Addition, string Why)> Picks, List<Named> Named, List<string> Keep, List<(Addition Addition, string Why)> Flags);

    public static Answer Read(JsonElement answer, IReadOnlyList<Addition> menu, DeckBrief brief)
    {
        var review = ReviewPrompt.Read(answer, menu, brief);
        var named = new List<Named>();
        if (answer.TryGetProperty("named", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray().Take(MaxNamed))
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("name", out var n) || n.GetString() is not { Length: > 0 } name) continue;
                var copies = item.TryGetProperty("copies", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var v) ? Math.Clamp(v, 1, 4) : 4;
                var why = item.TryGetProperty("why", out var w) ? CardRefs.Resolve(w.GetString() ?? "", brief) : "";
                named.Add(new Named(name.Trim(), copies, why));
            }
        }
        return new Answer(review.Summary, review.Picks, named, review.Keep, review.Flags);
    }
}

/// <summary>Card references in Claude's text: [[c3]] becomes [[Card Name]]; brackets around anything else are dropped.</summary>
public static partial class CardRefs
{
    public static string Resolve(string text, DeckBrief brief)
    {
        var names = brief.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return RefPattern().Replace(text, m =>
        {
            var inner = m.Groups[1].Value.Trim();
            if (brief.NameOf(inner) is { } name) return "[[" + name + "]]";
            var known = names.FirstOrDefault(n => string.Equals(n, inner, StringComparison.OrdinalIgnoreCase));
            return known is not null ? "[[" + known + "]]" : inner;
        }).Trim();
    }

    [GeneratedRegex(@"\[\[([^\[\]]{1,160})\]\]")]
    private static partial Regex RefPattern();
}
