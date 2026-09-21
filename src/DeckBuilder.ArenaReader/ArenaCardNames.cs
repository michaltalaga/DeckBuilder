using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DeckBuilder.ArenaReader;

/// <summary>
/// English card names from the card database Arena ships (MTGA_Data/Downloads/Raw/Raw_CardDatabase_*.mtga, SQLite).
/// With them the app can match printings its card index has no Arena id for, and name the digital-only cards.
/// </summary>
public static partial class ArenaCardNames
{
    private static readonly IReadOnlyDictionary<int, string> None = new Dictionary<int, string>();

    /// <summary>Names of the given Arena card ids from the Arena installed in <paramref name="installFolder"/>; empty when the database cannot be read.</summary>
    public static IReadOnlyDictionary<int, string> Read(string installFolder, IEnumerable<int> grpIds)
    {
        var raw = new DirectoryInfo(Path.Combine(installFolder, "MTGA_Data", "Downloads", "Raw"));
        // Arena keeps the previous database next to the current one until it cleans up.
        var database = raw.Exists ? raw.GetFiles("Raw_CardDatabase_*.mtga").MaxBy(f => f.LastWriteTimeUtc) : null;
        return database is null ? None : ReadDatabase(database.FullName, grpIds);
    }

    internal static IReadOnlyDictionary<int, string> ReadDatabase(string path, IEnumerable<int> grpIds)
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
                SELECT c.GrpId, l.Loc
                FROM Cards c JOIN Localizations_enUS l ON l.LocId = c.TitleId AND l.Formatted = 1
                WHERE c.GrpId IN (SELECT value FROM json_each($ids))
                """;
            command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
            var names = new Dictionary<int, string>(ids.Length);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.IsDBNull(1) ? "" : Markup().Replace(reader.GetString(1), "").Trim();
                if (name.Length > 0) names[reader.GetInt32(0)] = name;
            }
            return names;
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
