using System.Globalization;
using System.Text;
using DeckBuilder.Core.Assembly;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Reporting;

/// <summary>Markdown report of one deck (CLI output and snapshot tests).</summary>
public static class MarkdownReportRenderer
{
    public static string Render(Deck deck, CardIndex index, Language lang)
    {
        var pl = lang == Language.Pl;
        var sb = new StringBuilder();
        var f = deck.Feasibility;
        sb.Append("# ").Append(deck.Unit.Archetype.Name.Get(lang)).Append(" (").Append(deck.Unit.ColorCode).Append(")\n\n");
        sb.Append(pl ? "Synergia" : "Synergy").Append(": ").Append(F(deck.Synergy)).Append("/100 (")
          .Append(F(deck.LinksPerCard)).Append(pl ? " powiązań na kartę) · " : " links per card) · ")
          .Append(pl ? "wykonalność" : "feasibility").Append(": ").Append(F(f.Score)).Append("/100 · ")
          .Append(pl ? "spójność" : "coherence").Append(": ").Append(F(deck.Coherence.Total)).Append("/100 · ")
          .Append(pl ? "lądy" : "lands").Append(": ").Append(deck.LandCount).Append(" · ")
          .Append(pl ? "średni koszt" : "avg mana value").Append(": ").Append(F(deck.AverageMv)).Append("\n\n");

        if (deck.Warnings.Count > 0)
        {
            sb.Append(pl ? "## Uwagi\n" : "## Warnings\n");
            foreach (var w in deck.Warnings) sb.Append("- ").Append(Texts.Warning(w, lang)).Append('\n');
            sb.Append('\n');
        }

        Section(sb, pl ? "Stwory" : "Creatures", deck.Creatures, index, lang);
        Section(sb, pl ? "Czary" : "Spells", deck.Noncreatures, index, lang);

        sb.Append(pl ? "## Lądy\n" : "## Lands\n");
        foreach (var e in deck.NonbasicLands)
            sb.Append("- ").Append(e.Copies).Append("× ").Append(e.Card.Name).Append(" — ").Append(Texts.EntryReason(e, index, lang)).Append('\n');
        foreach (var color in Colors.Wubrg)
        {
            var n = deck.Basics.GetValueOrDefault(color);
            if (n > 0) sb.Append("- ").Append(n).Append("× ").Append(Colors.BasicLandName(color)).Append('\n');
        }
        sb.Append('\n');

        sb.Append(pl ? "## Krzywa many\n" : "## Mana curve\n");
        sb.Append("| ").Append(pl ? "koszt" : "mv").Append(" | 0 | 1 | 2 | 3 | 4 | 5+ |\n|---|---|---|---|---|---|---|\n");
        sb.Append("| ").Append(pl ? "talia" : "deck").Append(" | ").Append(string.Join(" | ", deck.Curve)).Append(" |\n");
        sb.Append("| ").Append(pl ? "cel" : "target").Append(" | ").Append(string.Join(" | ", deck.CurveTarget)).Append(" |\n\n");

        sb.Append(pl ? "## Źródła many\n" : "## Mana sources\n");
        foreach (var color in Colors.Each(deck.Unit.Colors))
            sb.Append("- ").Append(Texts.ColorName(color, lang)).Append(": ").Append(deck.SourcesFor(color)).Append('\n');
        sb.Append('\n');

        sb.Append(pl ? "## Minima archetypu\n" : "## Archetype quotas\n");
        foreach (var (quota, have) in deck.QuotaStatus)
            sb.Append("- ").Append(Texts.Selector(quota.Match, index, lang)).Append(": ").Append(have).Append('/').Append(quota.Min).Append('\n');
        sb.Append('\n');

        sb.Append(pl ? "## Eksport (Moxfield)\n```\n" : "## Export (Moxfield)\n```\n").Append(DeckExporter.Export(deck, ExportFormat.Moxfield)).Append("```\n");
        return sb.ToString();
    }

    /// <summary>The ranking table; <paramref name="synergy"/> (deck synergy by unit id) fills the Synergy column.</summary>
    public static string RenderRanking(IReadOnlyList<FeasibilityResult> ranked, CardIndex index, Language lang, IReadOnlyDictionary<string, double>? synergy = null)
    {
        var pl = lang == Language.Pl;
        var sb = new StringBuilder();
        sb.Append(pl ? "| Archetyp | Kolory | Synergia | Wynik | Silnik | Nagrody | Paliwo | Wsparcie | Głębia | Mana | Status |\n" : "| Archetype | Colors | Synergy | Score | Engine | Payoff | Fuel | Support | Depth | Mana | Status |\n");
        sb.Append("|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var r in ranked)
        {
            var status = r.PassesGate ? (pl ? "do zbudowania" : "buildable") : string.Join("; ", r.Failures.Select(x => Texts.GateFailure(x, index, lang)));
            var s = synergy is not null && synergy.TryGetValue(r.Unit.Id, out var v) ? F(v) : "";
            sb.Append("| ").Append(r.Unit.Archetype.Name.Get(lang)).Append(" | ").Append(r.Unit.ColorCode).Append(" | ").Append(s).Append(" | ").Append(F(r.Score))
              .Append(" | ").Append(P(r.Engine)).Append(" | ").Append(P(r.Payoff)).Append(" | ").Append(P(r.Fuel)).Append(" | ").Append(P(r.Support))
              .Append(" | ").Append(P(r.Depth)).Append(" | ").Append(P(r.Mana)).Append(" | ").Append(status).Append(" |\n");
        }
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, IEnumerable<DeckEntry> entries, CardIndex index, Language lang)
    {
        sb.Append("## ").Append(title).Append('\n');
        foreach (var e in entries)
        {
            sb.Append("- ").Append(e.Copies).Append("× ").Append(e.Card.Name).Append(' ').Append(e.Card.ManaCostText)
              .Append(" — ").Append(Texts.EntryReason(e, index, lang)).Append('\n');
            var first = e.Picks.FirstOrDefault();
            if (first is not null) sb.Append("  - ").Append(Texts.PickDetails(first, index, lang)).Append('\n');
        }
        sb.Append('\n');
    }

    private static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    private static string P(double v) => Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + "%";
}
