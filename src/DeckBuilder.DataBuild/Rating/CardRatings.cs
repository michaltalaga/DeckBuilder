using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeckBuilder.DataBuild.Rating;

/// <summary>
/// One line of config/card-ratings.jsonl: how strong a card is in 60-card constructed and how well it fits each archetype,
/// both 0-10, as judged by Claude from the card's rules text (see <see cref="CardRater"/>).
/// </summary>
public sealed class CardRating
{
    public string OracleId { get; set; } = "";
    public string Name { get; set; } = "";
    public int Rating { get; set; }
    public Dictionary<string, int> Fit { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Model that produced the rating, for re-rating a batch after a prompt or model change.</summary>
    public string? Model { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CardRating))]
public partial class RatingJsonContext : JsonSerializerContext
{
}

/// <summary>The committed ratings file: JSON lines sorted by name, keyed by Scryfall oracle id.</summary>
public static class RatingsFile
{
    public const string FileName = "card-ratings.jsonl";

    public static string PathIn(string configDir) => Path.Combine(configDir, FileName);

    public static Dictionary<string, CardRating> Load(string path)
    {
        var ratings = new Dictionary<string, CardRating>(StringComparer.Ordinal);
        if (!File.Exists(path)) return ratings;
        var line = 0;
        foreach (var text in File.ReadLines(path))
        {
            line++;
            if (string.IsNullOrWhiteSpace(text)) continue;
            var rating = JsonSerializer.Deserialize(text, RatingJsonContext.Default.CardRating)
                ?? throw new InvalidDataException($"{path}:{line}: empty rating.");
            if (rating.OracleId.Length == 0) throw new InvalidDataException($"{path}:{line}: oracleId is missing.");
            ratings[rating.OracleId] = rating;
        }
        return ratings;
    }

    public static string ToLine(CardRating rating) => JsonSerializer.Serialize(rating, RatingJsonContext.Default.CardRating);

    /// <summary>Rewrites the file sorted by name, then oracle id, so diffs stay small.</summary>
    public static void Save(string path, IEnumerable<CardRating> ratings)
    {
        var sb = new StringBuilder();
        foreach (var r in ratings.OrderBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.OracleId, StringComparer.Ordinal))
            sb.Append(ToLine(r)).Append('\n');
        File.WriteAllText(path, sb.ToString());
    }
}
