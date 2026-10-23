using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Design;

/// <summary>Invariants every deck the app builds must satisfy; a violation is a bug in the build, not a data problem.</summary>
public static class DeckValidator
{
    /// <param name="available">Copies of a card the deck may play: the ones owned, plus the ones crafted.</param>
    public static void Validate(IReadOnlyList<(Card Card, int Copies)> list, Color colors, Format? format, Func<Card, int> available)
    {
        var total = list.Sum(x => x.Copies);
        if (total != DeckChecks.DeckSize) throw new InvalidOperationException($"The deck has {total} cards, expected {DeckChecks.DeckSize}.");
        if (list.Select(x => x.Card.Id).Distinct().Count() != list.Count) throw new InvalidOperationException("The deck lists a card twice.");
        foreach (var (card, copies) in list)
        {
            if (copies <= 0) throw new InvalidOperationException($"{card.Name} has {copies} copies.");
            if (card.IsBasicLand) continue;
            var limit = format is { } rf && card.IsRestricted(rf) ? 1 : 4;
            if (copies > limit) throw new InvalidOperationException($"{card.Name} has more than {limit} copies.");
            if (copies > available(card)) throw new InvalidOperationException($"{card.Name}: {copies} copies but only {available(card)} owned or crafted.");
            if (!Colors.IsSubsetOf(card.Identity, colors)) throw new InvalidOperationException($"{card.Name} is outside the deck's colors {Colors.ToCode(colors)}.");
            if (format is { } f && !card.IsLegal(f)) throw new InvalidOperationException($"{card.Name} is not legal in {Formats.Key(f)}.");
        }
    }
}
