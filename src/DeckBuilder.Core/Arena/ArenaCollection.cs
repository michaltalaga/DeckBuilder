using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DeckBuilder.Core.Csv;

namespace DeckBuilder.Core.Arena;

/// <summary>
/// An MTG Arena collection, Arena card id (grpId) → copies, in the compact JSON the app passes around:
/// {"source":"mtga","cards":{"75452":2,…},"names":{"75452":"Inspiring Commander",…}}. Its rows carry the Arena id,
/// and the card's name when Arena's card database gave one: matching falls back to it for ids the index lacks.
/// </summary>
public static class ArenaCollection
{
    public const string ProviderId = "arena";
    public const string ProviderName = "MTG Arena";
    public const string Source = "mtga";

    /// <summary>Written by the earlier Player.log import; a browser may still keep one as its quick collection.</summary>
    private const string LogSource = "mtga-log";

    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowTrailingCommas = true };

    public static string ToJson(IReadOnlyDictionary<int, int> cards, IReadOnlyDictionary<int, string>? names = null)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("source", Source);
            writer.WriteStartObject("cards");
            foreach (var id in cards.Keys.Order()) writer.WriteNumber(id.ToString(CultureInfo.InvariantCulture), cards[id]);
            writer.WriteEndObject();
            if (names is { Count: > 0 })
            {
                writer.WriteStartObject("names");
                foreach (var id in names.Keys.Order()) writer.WriteString(id.ToString(CultureInfo.InvariantCulture), names[id]);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Reads the compact JSON; false for any other text.</summary>
    public static bool TryRead(string text, out Dictionary<int, int> cards, out Dictionary<int, string> names)
    {
        cards = new Dictionary<int, int>();
        names = new Dictionary<int, string>();
        var start = text.AsSpan().TrimStart().TrimStart('﻿');
        if (start.IsEmpty || start[0] != '{' || !text.Contains("\"source\"", StringComparison.Ordinal)) return false;
        try
        {
            using var document = JsonDocument.Parse(text, DocumentOptions);
            var root = document.RootElement;
            if (!root.TryGetProperty("source", out var source) || source.GetString() is not (Source or LogSource)) return false;
            if (root.TryGetProperty("cards", out var list) && list.ValueKind == JsonValueKind.Object)
            {
                foreach (var card in list.EnumerateObject())
                {
                    if (int.TryParse(card.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                        && card.Value.ValueKind == JsonValueKind.Number && card.Value.TryGetInt32(out var copies))
                        cards[id] = copies;
                }
            }
            if (root.TryGetProperty("names", out var titles) && titles.ValueKind == JsonValueKind.Object)
            {
                foreach (var title in titles.EnumerateObject())
                {
                    if (int.TryParse(title.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                        && title.Value.ValueKind == JsonValueKind.String && title.Value.GetString() is { Length: > 0 } name)
                        names[id] = name;
                }
            }
            return true;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>One row per Arena card id, in id order, named when <paramref name="names"/> knows the card.</summary>
    public static ParsedCollection ToParsed(IReadOnlyDictionary<int, int> cards, IReadOnlyDictionary<int, string>? names = null)
    {
        var rows = new List<CollectionRow>(cards.Count);
        foreach (var id in cards.Keys.Order())
        {
            if (id <= 0 || cards[id] <= 0) continue;
            var name = names?.GetValueOrDefault(id) ?? "";
            rows.Add(new CollectionRow(rows.Count + 1, name, cards[id], null, null, null, Finish.Unknown, null, id));
        }
        return new ParsedCollection { ProviderId = ProviderId, ProviderName = ProviderName, Rows = rows, Error = rows.Count == 0 ? "arena-empty" : null };
    }
}
