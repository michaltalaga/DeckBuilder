using DeckBuilder.Core.Model;

namespace DeckBuilder.Api.Engine;

/// <summary>Scryfall CDN image URLs of a printing; a card shows its canonical printing.</summary>
public static class CardImages
{
    public static string? Url(Card card, string size = "small", bool back = false) => UrlFor(card.CanonicalPrintingId, size, back);

    public static string? UrlFor(string? printingId, string size = "small", bool back = false)
    {
        if (string.IsNullOrEmpty(printingId) || !Guid.TryParse(printingId, out _)) return null;
        var face = back ? "back" : "front";
        return $"https://cards.scryfall.io/{size}/{face}/{printingId[0]}/{printingId[1]}/{printingId}.jpg";
    }
}
