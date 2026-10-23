using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Design;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Api.Ai;

/// <summary>
/// A deck as Claude reads it for the guide: its plan, and every card with its rules text and its role, under a short id ("c3") that Claude
/// uses to name it. Names in answers always come from these ids, so Claude cannot name a card the deck does not have.
/// </summary>
public sealed class DeckBrief
{
    private readonly Dictionary<string, string> _names;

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

    public static DeckBrief Of(IReadOnlyList<(Card Card, int Copies)> list, Color colors, DeckStats stats, DeckPlan? plan, CardTexts texts, Format? format)
    {
        var sb = new StringBuilder();
        sb.Append("Deck: ").Append(plan is { Name.Length: > 0 } ? plan.Name : "A deck").Append(" (").Append(Colors.ToCode(colors)).Append(')');
        if (plan is { Plan.Length: > 0 }) sb.Append(", ").Append(plan.Pace).Append(". Plan: ").Append(plan.Plan);
        sb.Append('\n');
        foreach (var p in plan?.Engine ?? [])
            sb.Append("Engine, ").Append(p.Name).Append(": ").Append(string.Join(", ", p.Enablers)).Append(" -> ").Append(string.Join(", ", p.Payoffs)).Append(". ").Append(p.How).Append('\n');
        sb.Append("Format: ").Append(format is { } f ? Formats.Key(f) : "any MTG Arena format").Append(", 60 cards, best of one.\n");
        sb.Append("Curve (spells by mana value 0/1/2/3/4/5+): ").Append(string.Join('/', stats.Curve)).Append(", average mana value ").Append(Number(stats.AverageMv)).Append(".\n");
        sb.Append("Lands: ").Append(stats.Lands);
        var basics = list.Where(x => x.Card.IsBasicLand).Select(x => $"{x.Copies} {x.Card.Name}").ToList();
        if (basics.Count > 0) sb.Append(" (").Append(string.Join(", ", basics)).Append(" and the nonbasic lands below)");
        sb.Append("; mana sources ").Append(string.Join(", ", Colors.Each(colors).Select(c => $"{Colors.Letter(c)} {stats.Sources[Colors.IndexOf(c)]}"))).Append(".\n\n");

        var ids = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        sb.Append("Cards (id · copies · name · cost · type, then the rules text and the card's role in this deck):\n");
        foreach (var (card, copies) in list.Where(x => !x.Card.IsBasicLand && x.Copies > 0).OrderBy(x => x.Card.IsLand))
        {
            var id = "c" + (ids.Count + 1).ToString(CultureInfo.InvariantCulture);
            ids.Add(id);
            names[id] = card.Name;
            sb.Append(id).Append(" · ").Append(copies).Append("× ");
            CardPool.AppendCard(sb, card, texts);
            if (plan?.NoteOf(card.Name) is { } note && (note.Roles.Count > 0 || note.Why.Length > 0))
                sb.Append("   Role: ").Append(string.Join(", ", note.Roles)).Append(note.Roles.Count > 0 && note.Why.Length > 0 ? "; " : "").Append(note.Why).Append('\n');
        }
        return new DeckBrief(sb.ToString(), ids, names);
    }

    private static string Number(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>Claude's guide to playing a deck: the question, the answer's JSON Schema, and reading the answer.</summary>
public static class GuidePrompt
{
    /// <summary>Part of the cache key: a new prompt writes new guides.</summary>
    public const string Version = "guide-2";

    public static string System(Language lang) => $"""
        You are an expert Magic: The Gathering player and coach. You explain to a player how to play a 60-card constructed deck on MTG Arena
        (best of one) built from the player's own cards around a plan and an engine: cards that make something happen and cards that pay
        it off. The deck's plan is given when there is one.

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

        Write every text in {DesignPrompts.LanguageName(lang)}; card names stay in English.
        """;

    public static string Schema(IReadOnlyList<string> ids)
    {
        var card = Schemas.Enum(ids);
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["plan"] = Schemas.Str(),
                ["pace"] = Schemas.Enum(Paces.All),
                ["keyCards"] = Schemas.Array(Schemas.Obj(("card", card.DeepClone()), ("text", Schemas.Str()))),
                ["synergies"] = Schemas.Array(Schemas.Obj(("cards", Schemas.Array(card.DeepClone())), ("text", Schemas.Str()))),
                ["keep"] = Schemas.Array(Schemas.Str()),
                ["mulligan"] = Schemas.Array(Schemas.Str()),
                ["turns"] = Schemas.Array(Schemas.Obj(("when", Schemas.Str()), ("text", Schemas.Str()))),
                ["tips"] = Schemas.Array(Schemas.Str()),
                ["watchOut"] = Schemas.Array(Schemas.Str()),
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
