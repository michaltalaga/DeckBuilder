using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Matching;

/// <summary>How a row was matched; the API sends the number. 0 and 1 (exact printing, Scryfall id) are no longer used.</summary>
public enum MatchMethod
{
    ExactName = 2,
    FaceName = 3,
    Fuzzy = 4,
    /// <summary>MTG Arena card id (grpId) resolved through the index's arena ids.</summary>
    ArenaId = 5,
}

/// <summary>One matched row of the export, with the printing it named as given (matching does not check it).</summary>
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

    public void Add(OwnedPrinting printing)
    {
        Printings.Add(printing);
        Quantity += printing.Quantity;
    }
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

    private OwnedCard[]? _byCardId;

    /// <summary>The cards in card id order (the engine's deterministic order), sorted once.</summary>
    public IReadOnlyList<OwnedCard> CardsById => _byCardId ??= Cards.OrderBy(c => c.Card.Id).ToArray();

    public int TotalCopies => Cards.Sum(c => c.Quantity);

    /// <summary>Rebuilds a collection from already-matched printings (e.g. resolved by a server) against a card index.</summary>
    public static Collection FromMatches(CardIndex index, IEnumerable<(int CardId, OwnedPrinting Printing)> matches, MatchReport report)
    {
        var owned = new Dictionary<int, OwnedCard>();
        foreach (var (cardId, printing) in matches)
        {
            if (cardId < 0 || cardId >= index.Cards.Length) continue;
            if (!owned.TryGetValue(cardId, out var entry)) owned[cardId] = entry = new OwnedCard(index.Cards[cardId]);
            entry.Add(printing);
            report.MatchedRows++;
            report.MatchedCopies += printing.Quantity;
            report.ByMethod[printing.Method] = report.ByMethod.GetValueOrDefault(printing.Method) + 1;
        }
        var cards = owned.Values.OrderBy(c => c.Card.Id).ToArray();
        report.MatchedCards = cards.Length;
        return new Collection(cards, report);
    }
}
