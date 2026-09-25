using System.Globalization;
using System.Text;
using System.Text.Json;
using DeckBuilder.Core.Archetypes;
using DeckBuilder.DataBuild.Build;

namespace DeckBuilder.DataBuild.Rating;

/// <summary>What Claude is asked for each batch of cards, and the JSON shape it must answer in.</summary>
public static class RatingPrompt
{
    public static string System(IReadOnlyList<ArchetypeDefinition> archetypes)
    {
        var sb = new StringBuilder();
        sb.Append("""
            You rate Magic: The Gathering cards for a deck builder that makes 60-card constructed decks from a player's own collection, at MTG Arena Standard and Historic power level.

            For every card you get, return:
            - rating: 0-10, how strong the card is in 60-card constructed overall, whatever deck it goes into.
            - fit: for every archetype listed below, 0-10, how good the card is as a main-deck card in that archetype's deck built in the card's colors. Combine power and synergy: a strong card the archetype wants scores high, a strong card the archetype has no use for scores low, and a modest card that is a key piece of the archetype's plan can still score well.

            Rating scale (use the whole range; most cards land between 2 and 5):
            - 10: defines competitive formats (Sheoldred, the Apocalypse)
            - 8-9: competitive staple played widely (Fatal Push, Llanowar Elves)
            - 6-7: good constructed card that competitive decks of its archetype play (Go for the Throat)
            - 4-5: solid in casual constructed, rarely competitive (Doom Blade, Vampire Nighthawk, Blood Artist)
            - 2-3: filler, playable when nothing better is available (Grizzly Bears)
            - 0-1: no place in constructed

            Fit scale:
            - 9-10: the archetype is built around it, or it is a top include (Blood Artist in aristocrats)
            - 6-8: a good include
            - 3-5: acceptable filler in that deck
            - 0-2: does not belong in that deck (Blood Artist in control)

            Lands: rate what they add to a deck of their colors (fixing, utility); fit is how much each archetype wants the land.
            Judge each card from the rules text given. Return every card exactly once, with its name exactly as given.

            Archetypes:

            """);
        foreach (var a in archetypes)
            sb.Append("- ").Append(a.Id).Append(": ").Append(a.Description.En).Append('\n');
        return sb.ToString();
    }

    /// <summary>JSON Schema for the answer: {"cards": [{"name", "rating", "fit": {archetype id: 0-10}}]}.</summary>
    public static string Schema(IReadOnlyList<ArchetypeDefinition> archetypes)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("type", "object");
            w.WriteStartObject("properties");
            w.WriteStartObject("cards");
            w.WriteString("type", "array");
            w.WriteStartObject("items");
            w.WriteString("type", "object");
            w.WriteStartObject("properties");
            w.WriteStartObject("name");
            w.WriteString("type", "string");
            w.WriteEndObject();
            w.WriteStartObject("rating");
            w.WriteString("type", "integer");
            w.WriteEndObject();
            w.WriteStartObject("fit");
            w.WriteString("type", "object");
            w.WriteStartObject("properties");
            foreach (var a in archetypes)
            {
                w.WriteStartObject(a.Id);
                w.WriteString("type", "integer");
                w.WriteEndObject();
            }
            w.WriteEndObject();
            WriteRequired(w, archetypes.Select(a => a.Id));
            w.WriteBoolean("additionalProperties", false);
            w.WriteEndObject();
            w.WriteEndObject();
            WriteRequired(w, ["name", "rating", "fit"]);
            w.WriteBoolean("additionalProperties", false);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
            WriteRequired(w, ["cards"]);
            w.WriteBoolean("additionalProperties", false);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteRequired(Utf8JsonWriter w, IEnumerable<string> names)
    {
        w.WriteStartArray("required");
        foreach (var n in names) w.WriteStringValue(n);
        w.WriteEndArray();
    }

    /// <summary>The batch as plain text: name, cost, type line, stats and rules text of every face.</summary>
    public static string Cards(IEnumerable<ProcessedCard> cards)
    {
        var sb = new StringBuilder();
        sb.Append("Rate these cards.\n\n");
        foreach (var card in cards)
        {
            sb.Append("## ").Append(card.Name).Append('\n');
            foreach (var face in card.Faces)
            {
                if (card.Faces.Length > 1) sb.Append("[").Append(face.Name).Append("] ");
                if (face.ManaCost.Length > 0) sb.Append(face.ManaCost).Append(' ');
                sb.Append(face.TypeLine);
                if (face.Power != -1) sb.Append(' ').Append(Stat(face.Power)).Append('/').Append(Stat(face.Toughness));
                sb.Append('\n');
                if (face.OracleText.Length > 0) sb.Append(face.OracleText).Append('\n');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string Stat(int value) => value == -2 ? "*" : value.ToString(CultureInfo.InvariantCulture);
}
