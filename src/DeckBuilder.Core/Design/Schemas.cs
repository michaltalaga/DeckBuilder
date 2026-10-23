using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeckBuilder.Core.Design;

/// <summary>Pieces of the JSON Schemas Claude answers in, and reading the answers defensively.</summary>
public static class Schemas
{
    /// <summary>
    /// Most ids written out as an enum. The schema travels on the CLI's command line (32k characters on Windows), so a card id enum
    /// appears once per schema; past this many ids, ids follow a pattern and the app drops the ones that name no card.
    /// </summary>
    public const int MaxEnum = 2500;

    public static JsonObject Str() => new() { ["type"] = "string" };

    public static JsonObject Int() => new() { ["type"] = "integer" };

    /// <summary>A string out of <paramref name="values"/>; any string when there are none (an empty enum is no valid schema).</summary>
    public static JsonObject Enum(IEnumerable<string> values)
    {
        var list = values.Select(v => (JsonNode)v).ToArray();
        return list.Length == 0 ? Str() : new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(list) };
    }

    /// <summary>A card id: one of <paramref name="ids"/> when they are few enough to list, else any id-shaped string.</summary>
    public static JsonObject Id(IReadOnlyList<string> ids)
        => ids.Count is > 0 and <= MaxEnum ? Enum(ids) : AnyId();

    /// <summary>An id-shaped string; for the second and later places a schema names cards (the app checks them).</summary>
    public static JsonObject AnyId() => new() { ["type"] = "string", ["pattern"] = "^c[0-9]+$" };

    public static JsonObject Array(JsonNode items) => new() { ["type"] = "array", ["items"] = items };

    public static JsonObject Obj(params (string Name, JsonNode Schema)[] properties)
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

    public static string Text(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    public static int Number(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    public static IEnumerable<JsonElement> Items(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    public static IEnumerable<string> Strings(JsonElement e, string name)
        => Items(e, name).Where(x => x.ValueKind == JsonValueKind.String).Select(x => (x.GetString() ?? "").Trim()).Where(x => x.Length > 0);
}
