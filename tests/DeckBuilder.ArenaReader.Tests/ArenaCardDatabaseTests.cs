using Microsoft.Data.Sqlite;

namespace DeckBuilder.ArenaReader.Tests;

public sealed class ArenaCardDatabaseTests : IDisposable
{
    private readonly string _install = Path.Combine(Path.GetTempPath(), "deckbuilder-arena-" + Guid.NewGuid().ToString("N"));

    private string Raw => Directory.CreateDirectory(Path.Combine(_install, "MTGA_Data", "Downloads", "Raw")).FullName;

    /// <summary>A card database in the shape Arena ships: titles live in Localizations_enUS, one row per Formatted variant.</summary>
    private void Database(string file, params (int GrpId, int TitleId, int Formatted, string? Title, bool Rebalanced)[] titles)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(Raw, file)};Pooling=False");
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE Cards(GrpId INTEGER PRIMARY KEY, TitleId INT, IsRebalanced BOOLEAN);
            CREATE TABLE Localizations_enUS(LocId INT NOT NULL, Formatted INT NOT NULL, Loc TEXT, PRIMARY KEY (LocId, Formatted));
            """;
        create.ExecuteNonQuery();
        foreach (var (grpId, titleId, formatted, title, rebalanced) in titles)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT OR IGNORE INTO Cards VALUES ($grpId, $titleId, $rebalanced);
                INSERT OR IGNORE INTO Localizations_enUS VALUES ($titleId, $formatted, $title);
                """;
            insert.Parameters.AddWithValue("$grpId", grpId);
            insert.Parameters.AddWithValue("$titleId", titleId);
            insert.Parameters.AddWithValue("$rebalanced", rebalanced);
            insert.Parameters.AddWithValue("$formatted", formatted);
            insert.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }
    }

    [Fact]
    public void DescribesCardsFromTheNewestCardDatabase()
    {
        Database("Raw_CardDatabase_old.mtga", (102832, 2, 1, "Outdated", false));
        File.SetLastWriteTimeUtc(Path.Combine(Raw, "Raw_CardDatabase_old.mtga"), DateTime.UtcNow.AddDays(-7));
        Database("Raw_CardDatabase_new.mtga",
            (101318, 1, 0, "Gilt-Leaf Alchemist (plain)", false),
            (101318, 1, 1, "<nobr>Gilt-Leaf</nobr> Alchemist", false),
            (102832, 2, 1, "Sylvan Library", false),
            (81229, 3, 1, "Blood Artist", true),
            (5, 4, 1, null, false));

        var cards = ArenaCardDatabase.Read(_install, [101318, 102832, 81229, 5, 999]);

        Assert.Equal(new Dictionary<int, ArenaCard>
        {
            [101318] = new("Gilt-Leaf Alchemist", false),
            [102832] = new("Sylvan Library", false),
            [81229] = new("Blood Artist", true),
            [5] = new("", false),
        }, cards);
    }

    [Fact]
    public void DescribesNothingWithoutAReadableDatabase()
    {
        Assert.Empty(ArenaCardDatabase.Read(_install, [1]));
        File.WriteAllText(Path.Combine(Raw, "Raw_CardDatabase_broken.mtga"), "not a database");
        Assert.Empty(ArenaCardDatabase.Read(_install, [1]));
    }

    [Fact]
    public void RebalancesOfOwnedCardsAreNotCountedTwice()
    {
        var read = new ArenaReadResult(ArenaReadStatus.Ok, new Dictionary<int, int> { [72268] = 1, [81229] = 1, [91372] = 1, [5] = 2 });
        var database = new Dictionary<int, ArenaCard>
        {
            [72268] = new("Blood Artist", false),
            [81229] = new("Blood Artist", true),                // Arena's A- twin of the copy above
            [91372] = new("Radha, Coalition Warlord", true),    // only the rebalanced version is owned: kept
        };

        var described = ArenaCollectionReader.Describe(read, database);

        Assert.Equal(new Dictionary<int, int> { [72268] = 1, [91372] = 1, [5] = 2 }, described.Cards);
        Assert.Equal(new Dictionary<int, string> { [72268] = "Blood Artist", [91372] = "Radha, Coalition Warlord" }, described.Names);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_install, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
