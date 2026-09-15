using System.Text.RegularExpressions;

namespace DeckBuilder.Core.Csv;

/// <summary>Turns one export format into <see cref="CollectionRow"/>s. Header matching is case-insensitive and column subsets are accepted.</summary>
public interface ICollectionProvider
{
    string Id { get; }
    string DisplayName { get; }
    bool CanHandle(CsvTable table);
    IEnumerable<CollectionRow> Read(CsvTable table);
}

internal static class ProviderHelpers
{
    public static IEnumerable<CollectionRow> ReadColumns(CsvTable table, int name, int qty, int set, int number, int id, int finish, int language, bool quantityDefaultsToOne)
    {
        var line = 1;
        foreach (var row in table.Rows)
        {
            line++;
            var cardName = CsvTable.Get(row, name);
            if (cardName.Length == 0) continue;
            var quantity = qty >= 0 ? CollectionRow.ParseQuantity(CsvTable.Get(row, qty)) : (quantityDefaultsToOne ? 1 : 0);
            yield return new CollectionRow(
                line,
                cardName,
                quantity,
                CollectionRow.Clean(CsvTable.Get(row, set))?.ToLowerInvariant(),
                CollectionRow.Clean(CsvTable.Get(row, number)),
                CollectionRow.Clean(CsvTable.Get(row, id)),
                CollectionRow.ParseFinish(CsvTable.Get(row, finish)),
                CollectionRow.Clean(CsvTable.Get(row, language)));
        }
    }
}

public sealed class ArchidektProvider : ICollectionProvider
{
    public string Id => "archidekt";
    public string DisplayName => "Archidekt";

    public bool CanHandle(CsvTable table)
        => table.Has("Name") && !table.Has("ManaBox ID") && !table.Has("Set code")
           && (table.Has("Edition Code") || table.Has("Finish") || table.Has("Scryfall ID") && table.Has("Quantity"));

    public IEnumerable<CollectionRow> Read(CsvTable table) => ProviderHelpers.ReadColumns(
        table,
        table.IndexOf("Name"),
        table.IndexOf("Quantity"),
        table.IndexOf("Edition Code"),
        table.IndexOf("Collector Number"),
        table.IndexOf("Scryfall ID"),
        table.IndexOf("Finish"),
        table.IndexOf("Language"),
        quantityDefaultsToOne: true);
}

public sealed class MoxfieldProvider : ICollectionProvider
{
    public string Id => "moxfield";
    public string DisplayName => "Moxfield";

    public bool CanHandle(CsvTable table) => table.Has("Name") && table.Has("Count") && (table.Has("Tradelist Count") || table.Has("Edition"));

    public IEnumerable<CollectionRow> Read(CsvTable table) => ProviderHelpers.ReadColumns(
        table,
        table.IndexOf("Name"),
        table.IndexOf("Count"),
        table.IndexOf("Edition"),
        table.IndexOf("Collector Number"),
        -1,
        table.IndexOf("Foil"),
        table.IndexOf("Language"),
        quantityDefaultsToOne: true);
}

public sealed class ManaBoxProvider : ICollectionProvider
{
    public string Id => "manabox";
    public string DisplayName => "ManaBox";

    public bool CanHandle(CsvTable table) => table.Has("Name") && (table.Has("ManaBox ID") || table.Has("Set code") && table.Has("Quantity"));

    public IEnumerable<CollectionRow> Read(CsvTable table) => ProviderHelpers.ReadColumns(
        table,
        table.IndexOf("Name"),
        table.IndexOf("Quantity"),
        table.IndexOf("Set code"),
        table.IndexOf("Collector number"),
        table.IndexOf("Scryfall ID"),
        table.IndexOf("Foil"),
        table.IndexOf("Language"),
        quantityDefaultsToOne: true);
}

/// <summary>Any spreadsheet with a name column and an optional quantity column.</summary>
public sealed class SimpleCsvProvider : ICollectionProvider
{
    private static readonly string[] NameColumns = ["Name", "Card", "Card Name", "Nazwa", "Karta"];
    private static readonly string[] QuantityColumns = ["Quantity", "Qty", "Count", "Amount", "Ilość", "Ilosc", "Sztuk"];
    private static readonly string[] SetColumns = ["Set", "Set code", "Set Code", "Edition", "Edition Code", "Code"];
    private static readonly string[] NumberColumns = ["Collector Number", "Collector number", "Number", "CN"];

    public string Id => "simple";
    public string DisplayName => "Simple CSV";

    public bool CanHandle(CsvTable table) => table.Has(NameColumns);

    public IEnumerable<CollectionRow> Read(CsvTable table) => ProviderHelpers.ReadColumns(
        table,
        table.IndexOf(NameColumns),
        table.IndexOf(QuantityColumns),
        table.IndexOf(SetColumns),
        table.IndexOf(NumberColumns),
        table.IndexOf("Scryfall ID", "Scryfall Id"),
        table.IndexOf("Finish", "Foil"),
        table.IndexOf("Language"),
        quantityDefaultsToOne: true);
}

/// <summary>Plain text lists: "4 Lightning Bolt (M10) 146", "4x Lightning Bolt", "Lightning Bolt".</summary>
public static partial class TextListParser
{
    [GeneratedRegex(@"^\s*(?:(?<qty>\d+)\s*[xX]?\s+)?(?<name>[^(\[]+?)(?:\s*\((?<set>[A-Za-z0-9_]{2,6})\))?(?:\s+(?<num>[A-Za-z0-9★†-]+))?\s*(?:\*F\*)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex LineRegex();

    public static bool LooksLikeList(string text)
    {
        var lines = 0;
        var matches = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('#')) continue;
            lines++;
            if (LineRegex().IsMatch(line) && !line.Contains(',')) matches++;
        }
        return lines > 0 && matches >= Math.Max(1, lines * 0.8);
    }

    public static IEnumerable<CollectionRow> Read(string text)
    {
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('#')) continue;
            if (IsSectionHeader(line)) continue;
            var m = LineRegex().Match(line);
            if (!m.Success) continue;
            var qty = m.Groups["qty"].Success ? CollectionRow.ParseQuantity(m.Groups["qty"].Value) : 1;
            var set = m.Groups["set"].Success ? m.Groups["set"].Value.ToLowerInvariant() : null;
            var num = m.Groups["num"].Success && set is not null ? m.Groups["num"].Value : null;
            var name = m.Groups["name"].Value.Trim();
            if (num is null && m.Groups["num"].Success) name = (name + " " + m.Groups["num"].Value).Trim();
            yield return new CollectionRow(lineNo, name, qty, set, num, null, Finish.Unknown, null);
        }
    }

    private static bool IsSectionHeader(string line)
    {
        var l = line.TrimEnd(':').Trim().ToLowerInvariant();
        return l is "deck" or "sideboard" or "commander" or "companion" or "maybeboard" or "mainboard" or "main" or "sb";
    }
}
