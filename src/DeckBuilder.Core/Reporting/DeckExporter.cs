using System.Text;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Reporting;

public enum ExportFormat
{
    Moxfield = 0,
    Archidekt = 1,
}

/// <summary>Deck list text in the paste formats of Moxfield ("4 Name (SET) 123") and Archidekt ("4x Name (set)").</summary>
public static class DeckExporter
{
    public static string Export(Deck deck, ExportFormat format)
    {
        var sb = new StringBuilder();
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

    private static string Line(DeckEntry entry, ExportFormat format)
    {
        var card = entry.Card;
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
