using DeckBuilder.Core.Arena;

namespace DeckBuilder.Core.Csv;

public sealed class ParsedCollection
{
    public required string ProviderId { get; init; }
    public required string ProviderName { get; init; }
    public required IReadOnlyList<CollectionRow> Rows { get; init; }
    public string? Error { get; init; }
    public string[] Header { get; init; } = [];
    /// <summary>Set for MTG Arena imports: what the rows were built from.</summary>
    public ArenaImportInfo? Arena { get; init; }
}

/// <summary>Detects the export format from the header (the shape of a plain text list, or an MTG Arena log) and reads rows.</summary>
public static class ProviderDetector
{
    public static readonly ICollectionProvider[] Providers =
    [
        new ManaBoxProvider(),
        new MoxfieldProvider(),
        new ArchidektProvider(),
        new SimpleCsvProvider(),
    ];

    public static ICollectionProvider? GetById(string id)
        => Providers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public static ICollectionProvider? Detect(CsvTable table)
        => Providers.FirstOrDefault(p => p.CanHandle(table));

    /// <summary>Parses CSV text (any supported header), a plain "4 Card Name" list, or an MTG Arena log / Arena JSON export.</summary>
    public static ParsedCollection Parse(string text, string? providerId = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ParsedCollection { ProviderId = "", ProviderName = "", Rows = [], Error = "empty" };

        if (providerId is not null && !string.Equals(providerId, "auto", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(providerId, "text", StringComparison.OrdinalIgnoreCase))
                return new ParsedCollection { ProviderId = "text", ProviderName = "Text list", Rows = TextListParser.Read(text).ToList() };
            if (string.Equals(providerId, ArenaCollection.ProviderId, StringComparison.OrdinalIgnoreCase))
                return ArenaLogParser.ParseText(text).ToParsed();
            var forced = GetById(providerId);
            if (forced is null)
                return new ParsedCollection { ProviderId = providerId, ProviderName = providerId, Rows = [], Error = "unknown-provider" };
            var forcedTable = CsvParser.Parse(text);
            return new ParsedCollection { ProviderId = forced.Id, ProviderName = forced.DisplayName, Rows = forced.Read(forcedTable).ToList(), Header = forcedTable.Header };
        }

        if (ArenaLogParser.LooksLikeArenaLog(text))
            return ArenaLogParser.ParseText(text).ToParsed();

        var table = CsvParser.Parse(text);
        var provider = Detect(table);
        if (provider is not null)
            return new ParsedCollection { ProviderId = provider.Id, ProviderName = provider.DisplayName, Rows = provider.Read(table).ToList(), Header = table.Header };

        if (TextListParser.LooksLikeList(text))
            return new ParsedCollection { ProviderId = "text", ProviderName = "Text list", Rows = TextListParser.Read(text).ToList() };

        return new ParsedCollection { ProviderId = "", ProviderName = "", Rows = [], Error = "unknown-format", Header = table.Header };
    }
}
