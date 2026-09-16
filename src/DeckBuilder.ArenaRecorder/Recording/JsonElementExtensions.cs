using System.Text.Json;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>Lenient reads of Arena's JSON: a missing property or an unexpected type just yields nothing.</summary>
public static class JsonElementExtensions
{
    public static bool TryGet(this JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null)
            return true;
        value = default;
        return false;
    }

    public static string? GetStringOrNull(this JsonElement element, string name)
        => element.TryGet(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static int? GetIntOrNull(this JsonElement element, string name)
        => element.TryGet(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    public static long? GetLongOrNull(this JsonElement element, string name)
        => element.TryGet(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    public static IEnumerable<JsonElement> ArrayOrEmpty(this JsonElement element, string name)
        => element.TryGet(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : Enumerable.Empty<JsonElement>();
}
