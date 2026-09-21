using Microsoft.Data.Sqlite;

namespace DeckBuilder.ArenaReader.Tests;

public sealed class ArenaCardNamesTests : IDisposable
{
    private readonly string _install = Path.Combine(Path.GetTempPath(), "deckbuilder-arena-" + Guid.NewGuid().ToString("N"));

    private string Raw => Directory.CreateDirectory(Path.Combine(_install, "MTGA_Data", "Downloads", "Raw")).FullName;

    /// <summary>A card database in the shape Arena ships: titles live in Localizations_enUS, one row per Formatted variant.</summary>
    private void Database(string file, params (int GrpId, int TitleId, int Formatted, string? Title)[] titles)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(Raw, file)};Pooling=False");
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = """
            CREATE TABLE Cards(GrpId INTEGER PRIMARY KEY, TitleId INT);
            CREATE TABLE Localizations_enUS(LocId INT NOT NULL, Formatted INT NOT NULL, Loc TEXT, PRIMARY KEY (LocId, Formatted));
            """;
        create.ExecuteNonQuery();
        foreach (var (grpId, titleId, formatted, title) in titles)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT OR IGNORE INTO Cards VALUES ($grpId, $titleId); INSERT INTO Localizations_enUS VALUES ($titleId, $formatted, $title);";
            insert.Parameters.AddWithValue("$grpId", grpId);
            insert.Parameters.AddWithValue("$titleId", titleId);
            insert.Parameters.AddWithValue("$formatted", formatted);
            insert.Parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }
    }

    [Fact]
    public void NamesCardsFromTheNewestCardDatabase()
    {
        Database("Raw_CardDatabase_old.mtga", (102832, 2, 1, "Outdated"));
        File.SetLastWriteTimeUtc(Path.Combine(Raw, "Raw_CardDatabase_old.mtga"), DateTime.UtcNow.AddDays(-7));
        Database("Raw_CardDatabase_new.mtga",
            (101318, 1, 0, "Gilt-Leaf Alchemist (plain)"),
            (101318, 1, 1, "<nobr>Gilt-Leaf</nobr> Alchemist"),
            (102832, 2, 1, "Sylvan Library"),
            (5, 3, 1, null));

        var names = ArenaCardNames.Read(_install, [101318, 102832, 5, 999]);

        Assert.Equal(new Dictionary<int, string> { [101318] = "Gilt-Leaf Alchemist", [102832] = "Sylvan Library" }, names);
    }

    [Fact]
    public void NamesNothingWithoutAReadableDatabase()
    {
        Assert.Empty(ArenaCardNames.Read(_install, [1]));
        File.WriteAllText(Path.Combine(Raw, "Raw_CardDatabase_broken.mtga"), "not a database");
        Assert.Empty(ArenaCardNames.Read(_install, [1]));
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
