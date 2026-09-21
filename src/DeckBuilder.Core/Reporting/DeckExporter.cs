using System.Text;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Reporting;

public enum ExportFormat
{
    Moxfield = 0,
    Archidekt = 1,
    Arena = 2,
}

/// <summary>
/// Deck list text in the paste formats of Moxfield ("4 Name (SET) 123"), Archidekt ("4x Name (set)") and the MTG Arena
/// import ("Deck", then "4 Name").
/// </summary>
public static class DeckExporter
{
    public static string Export(Deck deck, ExportFormat format)
    {
        var sb = new StringBuilder();
        if (format == ExportFormat.Arena) sb.Append("Deck\n");
        foreach (var entry in deck.Spells.Concat(deck.NonbasicLands))
            sb.Append(Line(entry, format)).Append('\n');
        foreach (var color in Colors.Wubrg)
        {
            var n = deck.Basics.GetValueOrDefault(color);
            if (n <= 0) continue;
            sb.Append(format == ExportFormat.Archidekt ? $"{n}x {Colors.BasicLandName(color)}" : $"{n} {Colors.BasicLandName(color)}").Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The name MTG Arena knows a card by: split cards keep both halves ("Fire // Ice"), every other card with several
    /// faces goes by its front face (adventures, double-faced cards).
    /// </summary>
    public static string ArenaName(Card card)
        => card.Layout != Layout.Split && card.Faces.Length > 1 ? card.Faces[0].Name : card.Name;

    private static string Line(DeckEntry entry, ExportFormat format)
    {
        var card = entry.Card;
        // No set for Arena: the canonical printing is often one Arena does not have; without a set Arena picks the printing.
        if (format == ExportFormat.Arena) return $"{entry.Copies} {ArenaName(card)}";
        var preferred = entry.Owned?.PreferredPrinting;
        var set = preferred?.SetCode ?? card.Set;
        var number = preferred?.CollectorNumber ?? card.CollectorNumber;
        return format switch
        {
            ExportFormat.Archidekt => set.Length == 0 ? $"{entry.Copies}x {card.Name}" : $"{entry.Copies}x {card.Name} ({set.ToLowerInvariant()})",
            _ => set.Length == 0 ? $"{entry.Copies} {card.Name}" : $"{entry.Copies} {card.Name} ({set.ToUpperInvariant()}) {number}".TrimEnd(),
        };
    }
}
