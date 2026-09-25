using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DeckBuilder.ArenaReader;

/// <summary>A card as Arena's card database describes it; <paramref name="Rebalanced"/> marks an Alchemy "A-" version.</summary>
public sealed record ArenaCard(string Name, bool Rebalanced);

/// <summary>
/// The card database Arena ships (MTGA_Data/Downloads/Raw/Raw_CardDatabase_*.mtga, SQLite). Its English names let the
/// app match printings its card index has no Arena id for and name the digital-only cards; its rebalance flags tell
/// the Alchemy versions Arena grants alongside the cards they rebalance.
/// </summary>
public static partial class ArenaCardDatabase
{
    private static readonly IReadOnlyDictionary<int, ArenaCard> None = new Dictionary<int, ArenaCard>();

    /// <summary>The given Arena card ids as described by the Arena installed in <paramref name="installFolder"/>; empty when its database cannot be read.</summary>
    public static IReadOnlyDictionary<int, ArenaCard> Read(string installFolder, IEnumerable<int> grpIds)
    {
        var raw = new DirectoryInfo(Path.Combine(installFolder, "MTGA_Data", "Downloads", "Raw"));
        // Arena keeps the previous database next to the current one until it cleans up.
        var database = raw.Exists ? raw.GetFiles("Raw_CardDatabase_*.mtga").MaxBy(f => f.LastWriteTimeUtc) : null;
        return database is null ? None : ReadDatabase(database.FullName, grpIds);
    }

    internal static IReadOnlyDictionary<int, ArenaCard> ReadDatabase(string path, IEnumerable<int> grpIds)
    {
        var ids = grpIds.Distinct().ToArray();
        if (ids.Length == 0) return None;
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            // Every title has its Formatted = 1 text, which may carry display markup such as <nobr>.
            command.CommandText = """
                SELECT c.GrpId, l.Loc, c.IsRebalanced
                FROM Cards c LEFT JOIN Localizations_enUS l ON l.LocId = c.TitleId AND l.Formatted = 1
                WHERE c.GrpId IN (SELECT value FROM json_each($ids))
                """;
            command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
            var cards = new Dictionary<int, ArenaCard>(ids.Length);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.IsDBNull(1) ? "" : Markup().Replace(reader.GetString(1), "").Trim();
                cards[reader.GetInt32(0)] = new ArenaCard(name, !reader.IsDBNull(2) && reader.GetInt32(2) != 0);
            }
            return cards;
        }
        catch (SqliteException)
        {
            // A locked or reshaped database: the cards still import by Arena id.
            return None;
        }
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Markup();
}
