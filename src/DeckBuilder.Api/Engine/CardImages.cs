using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Api.Engine;

/// <summary>Scryfall CDN image URLs for a card: the owned printing when it was matched exactly, else the canonical printing.</summary>
public static class CardImages
{
    public static string? Url(Card card, OwnedCard? owned, string size = "small", bool back = false)
    {
        var id = owned?.PreferredPrintingId;
        if (string.IsNullOrEmpty(id) || !Guid.TryParse(id, out _)) id = card.CanonicalPrintingId;
        return UrlFor(id, size, back);
    }

    public static string? UrlFor(string? printingId, string size = "small", bool back = false)
    {
        if (string.IsNullOrEmpty(printingId) || !Guid.TryParse(printingId, out _)) return null;
        var face = back ? "back" : "front";
        return $"https://cards.scryfall.io/{size}/{face}/{printingId[0]}/{printingId[1]}/{printingId}.jpg";
    }
}
