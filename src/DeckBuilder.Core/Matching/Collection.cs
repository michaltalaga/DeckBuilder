using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Matching;

public enum MatchMethod
{
    Printing = 0,
    ScryfallId = 1,
    ExactName = 2,
    FaceName = 3,
    Fuzzy = 4,
    /// <summary>MTG Arena card id (grpId) resolved through the index's arena ids.</summary>
    ArenaId = 5,
}

/// <summary>One matched row of the export, kept for export lines and thumbnails.</summary>
public sealed record OwnedPrinting(int Line, string? ScryfallId, string? SetCode, string? CollectorNumber, Finish Finish, int Quantity, MatchMethod Method);

public sealed class OwnedCard
{
    public OwnedCard(Card card)
    {
        Card = card;
    }

    public Card Card { get; }
    public int Quantity { get; private set; }
    public List<OwnedPrinting> Printings { get; } = new();

    internal void Add(OwnedPrinting printing)
    {
        Printings.Add(printing);
        Quantity += printing.Quantity;
    }

    /// <summary>The most-owned printing that was resolved exactly; null when only names were matched.</summary>
    public OwnedPrinting? PreferredPrinting
        => Printings.Where(p => p.Method is MatchMethod.Printing or MatchMethod.ScryfallId && p.SetCode is not null && p.CollectorNumber is not null)
            .OrderByDescending(p => p.Quantity).ThenBy(p => p.Line).FirstOrDefault();

    public string? PreferredPrintingId => PreferredPrinting?.ScryfallId;
}

public sealed record UnmatchedRow(int Line, string Name, int Quantity, string? Suggestion, int Distance);

public sealed record FuzzyMatch(int Line, string RawName, Card Card, int Distance);

public sealed record ExcludedRow(int Line, string Name, int Quantity, string Reason);

public sealed class MatchReport
{
    public int TotalRows { get; set; }
    public int MatchedRows { get; set; }
    public int MatchedCards { get; set; }
    public int MatchedCopies { get; set; }
    public Dictionary<MatchMethod, int> ByMethod { get; } = new();
    public List<UnmatchedRow> Unmatched { get; } = new();
    public List<FuzzyMatch> Fuzzy { get; } = new();
    public List<ExcludedRow> Excluded { get; } = new();
}

public sealed class Collection
{
    public Collection(IReadOnlyList<OwnedCard> cards, MatchReport report)
    {
        Cards = cards;
        Report = report;
    }

    public IReadOnlyList<OwnedCard> Cards { get; }
    public MatchReport Report { get; }

    public int TotalCopies => Cards.Sum(c => c.Quantity);
}
