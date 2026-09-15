using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Assembly;

/// <summary>Invariants every built deck must satisfy; a violation is a bug in the assembler, not a data problem.</summary>
public static class DeckValidator
{
    public static void Validate(Deck deck, Format? format)
    {
        if (deck.TotalCards != DeckAssembler.DeckSize)
            throw new InvalidOperationException($"Deck {deck.Id} has {deck.TotalCards} cards, expected {DeckAssembler.DeckSize}.");

        foreach (var entry in deck.Spells.Concat(deck.NonbasicLands))
        {
            var card = entry.Card;
            if (entry.Copies <= 0) throw new InvalidOperationException($"{card.Name} has {entry.Copies} copies.");
            if (entry.Copies > 4) throw new InvalidOperationException($"{card.Name} has more than 4 copies.");
            if (entry.Owned is not null && entry.Copies > entry.Owned.Quantity)
                throw new InvalidOperationException($"{card.Name}: {entry.Copies} copies but only {entry.Owned.Quantity} owned.");
            if (!Colors.IsSubsetOf(card.Identity, deck.Unit.Colors))
                throw new InvalidOperationException($"{card.Name} is outside the color identity {deck.Unit.ColorCode}.");
            if (format is { } f)
            {
                if (!card.IsLegal(f)) throw new InvalidOperationException($"{card.Name} is not legal in {Formats.Key(f)}.");
                if (card.IsRestricted(f) && entry.Copies > 1) throw new InvalidOperationException($"{card.Name} is restricted in {Formats.Key(f)}.");
            }
        }

        var names = deck.Spells.Concat(deck.NonbasicLands).Select(e => e.Card.Id).ToList();
        if (names.Distinct().Count() != names.Count)
            throw new InvalidOperationException($"Deck {deck.Id} lists a card twice.");
    }
}
