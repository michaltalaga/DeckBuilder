namespace DeckBuilder.Core.Matching;

/// <summary>Resolves printings (set + collector number, or Scryfall id) to card ids. The host loads shards for the sets it needs.</summary>
public interface IPrintingLookup
{
    /// <summary>True when a printing shard exists for the set code (even if not loaded).</summary>
    bool HasSet(string setCode);

    bool TryResolve(string setCode, string collectorNumber, out int cardId, out string printingId);

    bool TryResolveId(string scryfallId, out int cardId);
}

public sealed class NullPrintingLookup : IPrintingLookup
{
    public static readonly NullPrintingLookup Instance = new();

    public bool HasSet(string setCode) => false;

    public bool TryResolve(string setCode, string collectorNumber, out int cardId, out string printingId)
    {
        cardId = -1;
        printingId = "";
        return false;
    }

    public bool TryResolveId(string scryfallId, out int cardId)
    {
        cardId = -1;
        return false;
    }
}

public static class CollectorNumbers
{
    /// <summary>Lower-case, trimmed, leading zeros removed; "★" and "†" kept because Scryfall distinguishes them.</summary>
    public static string Normalize(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return "";
        var n = number.Trim().ToLowerInvariant();
        var i = 0;
        while (i < n.Length - 1 && n[i] == '0') i++;
        return n[i..];
    }
}
