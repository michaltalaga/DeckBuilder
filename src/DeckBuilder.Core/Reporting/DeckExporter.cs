using System.Text;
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
    /// <summary>A deck list (basic lands as cards) in the paste format: its nonland cards and nonbasic lands as listed, then the basics.</summary>
    public static string Export(IReadOnlyList<(Card Card, int Copies)> list, ExportFormat format)
    {
        var sb = new StringBuilder();
        if (format == ExportFormat.Arena) sb.Append("Deck\n");
        foreach (var (card, copies) in list.Where(x => x.Copies > 0).OrderBy(x => x.Card.IsBasicLand))
            sb.Append(Line(card, copies, format)).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// The name MTG Arena knows a card by: split cards keep both halves ("Fire // Ice"), every other card with several
    /// faces goes by its front face (adventures, double-faced cards).
    /// </summary>
    public static string ArenaName(Card card)
        => card.Layout != Layout.Split && card.Faces.Length > 1 ? card.Faces[0].Name : card.Name;

    private static string Line(Card card, int copies, ExportFormat format)
    {
        if (card.IsBasicLand) return format == ExportFormat.Archidekt ? $"{copies}x {card.Name}" : $"{copies} {card.Name}";
        // No set for Arena: the canonical printing is often one Arena does not have; without a set Arena picks the printing.
        if (format == ExportFormat.Arena) return $"{copies} {ArenaName(card)}";
        // The canonical printing: the set and number of an imported row are not checked against the index.
        var set = card.Set;
        return format switch
        {
            ExportFormat.Archidekt => set.Length == 0 ? $"{copies}x {card.Name}" : $"{copies}x {card.Name} ({set.ToLowerInvariant()})",
            _ => set.Length == 0 ? $"{copies} {card.Name}" : $"{copies} {card.Name} ({set.ToUpperInvariant()}) {card.CollectorNumber}".TrimEnd(),
        };
    }
}
