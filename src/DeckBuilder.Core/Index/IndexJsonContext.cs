using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckBuilder.Core.Index;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(IndexDocument))]
[JsonSerializable(typeof(IndexMeta))]
[JsonSerializable(typeof(IndexManifest))]
[JsonSerializable(typeof(Dictionary<string, PrintingEntry>))]
[JsonSerializable(typeof(string[]))]
public partial class IndexJsonContext : JsonSerializerContext
{
}
