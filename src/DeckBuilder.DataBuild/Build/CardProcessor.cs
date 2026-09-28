using System.Text.RegularExpressions;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Scryfall;
using DeckBuilder.DataBuild.Tagging;

namespace DeckBuilder.DataBuild.Build;

public sealed class FaceData
{
    public required string Name { get; init; }
    public required string ManaCost { get; init; }
    public required string TypeLine { get; init; }
    public required string OracleText { get; init; }
    public required int Power { get; init; }
    public required int Toughness { get; init; }
    public required Color Colors { get; init; }
}

/// <summary>One playable oracle card with everything the index needs, derived from its canonical printing.</summary>
public sealed class ProcessedCard
{
    public required string OracleId { get; init; }
    public required string Name { get; init; }
    public required string PrimaryManaCost { get; init; }
    public required int Cmc { get; init; }
    public required int EffectiveMv { get; init; }
    public required CardType Types { get; init; }
    public required string TypeLine { get; init; }
    public required Color Colors { get; init; }
    public required Color Identity { get; init; }
    public required Color Produced { get; init; }
    public required int LegalityMask { get; init; }
    public required Rarity Rarity { get; init; }
    public required int Power { get; init; }
    public required int Toughness { get; init; }
    public required int EdhrecRank { get; init; }
    public required Layout Layout { get; init; }
    /// <summary>All faces (at least one). Only multi-face cards write faces into the index.</summary>
    public required FaceData[] Faces { get; init; }
    public required string[] Keywords { get; init; }
    public required string CanonicalPrintingId { get; init; }
    public required string Set { get; init; }
    public required string CollectorNumber { get; init; }
    public required string? ImageSmall { get; init; }
    public List<TagHit> Tags { get; } = new();
    /// <summary>Constructed strength 0-10 from config/card-ratings.jsonl; -1 when not rated.</summary>
    public int Rating { get; set; } = -1;
    /// <summary>Lowest rarity among the MTG Arena printings (the wildcard crafting it takes), -1 when the card is not on Arena.</summary>
    public int ArenaRarity { get; set; } = -1;
    /// <summary>Fit 0-10 by archetype id; null when not rated.</summary>
    public IReadOnlyDictionary<string, int>? Fit { get; set; }

    public TaggableCard ToTaggable()
    {
        var faces = Faces.Select(f => new FaceText
        {
            Oracle = OracleTextProcessor.Process(f.OracleText, f.Name, Name),
            TypeLine = f.TypeLine.ToLowerInvariant(),
            Subtypes = TypeLineParser.ParseSubtypes(f.TypeLine),
            Mv = ManaCost.Parse(f.ManaCost).ManaValue,
            HasX = ManaCost.Parse(f.ManaCost).HasX,
            Power = f.Power,
        }).ToArray();
        return new TaggableCard
        {
            Faces = faces,
            Keywords = Keywords.Select(k => k.ToLowerInvariant()).ToArray(),
            EffectiveMv = EffectiveMv,
            Power = Power,
            ProducedColors = Model_Count(Produced),
            Changeling = (Types & CardType.Changeling) != 0,
        };
    }

    private static int Model_Count(Color c) => Core.Model.Colors.Count(c);
}

public sealed record PrintingRecord(string Set, string CollectorNumber, string OracleId, string PrintingId);

/// <summary>A printing that exists on MTG Arena: its Arena card id (grpId), oracle id and name (the name places "A-" rebalanced cards).</summary>
public sealed record ArenaPrinting(int ArenaId, string OracleId, string Name);

/// <summary>Aggregates every printing of the bulk file into one canonical entry per oracle id and filters non-playables.</summary>
public sealed class CardProcessor
{
    private static readonly HashSet<string> ExcludedLayouts = new(StringComparer.Ordinal)
    {
        "token", "double_faced_token", "emblem", "art_series", "augment", "host", "planar", "scheme", "vanguard",
    };

    private static readonly HashSet<string> ExcludedSetTypes = new(StringComparer.Ordinal)
    {
        "token", "memorabilia", "minigame", "alchemy", "funny",
    };

    private static readonly string[] ExcludedTypePrefixes =
    [
        "Token", "Emblem", "Conspiracy", "Phenomenon", "Plane ", "Plane —", "Scheme", "Vanguard", "Dungeon", "Stickers", "Attraction", "Card",
    ];

    private sealed class Aggregate
    {
        public required ScryfallCard Canonical { get; set; }
        public required int CanonicalScore { get; set; }
        public bool AnyPaper { get; set; }
    }

    private readonly Dictionary<string, Aggregate> _byOracle = new(StringComparer.Ordinal);
    private readonly List<PrintingRecord> _printings = new();
    private readonly List<ArenaPrinting> _arena = new();
    private readonly Dictionary<string, Rarity> _arenaRarity = new(StringComparer.Ordinal);

    public Dictionary<string, int> Skipped { get; } = new(StringComparer.Ordinal);

    public int PrintingsSeen { get; private set; }

    public IReadOnlyList<PrintingRecord> Printings => _printings;

    /// <summary>Every printing with an Arena id, including Alchemy rebalances and digital-only printings the index skips.</summary>
    public IReadOnlyList<ArenaPrinting> ArenaPrintings => _arena;

    public void Add(ScryfallCard card)
    {
        PrintingsSeen++;
        var oracleId = card.OracleId ?? card.CardFaces?.FirstOrDefault()?.OracleId;
        if (oracleId is null)
        {
            Skip("no-oracle-id");
            return;
        }
        if (card.ArenaId is { } arenaId) _arena.Add(new ArenaPrinting(arenaId, oracleId, card.Name));
        if (card.ArenaId is not null || card.Games?.Contains("arena") == true)
        {
            // Crafting takes a wildcard of the lowest rarity the card was printed at on Arena; special and bonus sheets count as mythic.
            var rarity = ParseRarity(card.Rarity);
            if (rarity > Rarity.Mythic) rarity = Rarity.Mythic;
            if (!_arenaRarity.TryGetValue(oracleId, out var known) || rarity < known) _arenaRarity[oracleId] = rarity;
        }
        if (ExcludedLayouts.Contains(card.Layout))
        {
            Skip("layout:" + card.Layout);
            return;
        }
        if (ExcludedSetTypes.Contains(card.SetType))
        {
            Skip("set-type:" + card.SetType);
            return;
        }
        var typeLine = card.TypeLine ?? card.CardFaces?.FirstOrDefault()?.TypeLine ?? "";
        foreach (var prefix in ExcludedTypePrefixes)
        {
            if (typeLine.StartsWith(prefix, StringComparison.Ordinal) && (prefix != "Card" || typeLine == "Card"))
            {
                Skip("type:" + prefix.Trim(' ', '—'));
                return;
            }
        }

        var paper = !card.Digital && (card.Games is null || card.Games.Length == 0 || card.Games.Contains("paper"));
        _printings.Add(new PrintingRecord(card.Set.ToLowerInvariant(), CollectorNumbers.Normalize(card.CollectorNumber), oracleId, card.Id));

        var score = CanonicalScore(card, paper);
        if (!_byOracle.TryGetValue(oracleId, out var agg))
        {
            _byOracle[oracleId] = new Aggregate { Canonical = card, CanonicalScore = score, AnyPaper = paper };
            return;
        }
        agg.AnyPaper |= paper;
        if (score > agg.CanonicalScore
            || (score == agg.CanonicalScore && (string.CompareOrdinal(card.ReleasedAt, agg.Canonical.ReleasedAt) > 0
                || (card.ReleasedAt == agg.Canonical.ReleasedAt && string.CompareOrdinal(card.Id, agg.Canonical.Id) < 0))))
        {
            agg.Canonical = card;
            agg.CanonicalScore = score;
        }
    }

    private void Skip(string reason) => Skipped[reason] = Skipped.GetValueOrDefault(reason) + 1;

    private static int CanonicalScore(ScryfallCard card, bool paper)
    {
        var score = 0;
        if (!card.Digital) score += 16;
        if (paper) score += 8;
        if (!card.Promo) score += 4;
        if (card.HighresImage == true) score += 2;
        if (card.SetType is "core" or "expansion" or "masters" or "draft_innovation" or "commander" or "starter") score += 1;
        return score;
    }

    /// <summary>Playable cards in deterministic order (name, then oracle id) with their derived fields.</summary>
    public List<ProcessedCard> Finish()
    {
        var result = new List<ProcessedCard>(_byOracle.Count);
        foreach (var (oracleId, agg) in _byOracle)
        {
            if (!agg.AnyPaper)
            {
                Skip("digital-only");
                continue;
            }
            var processed = Derive(oracleId, agg.Canonical);
            if (_arenaRarity.TryGetValue(oracleId, out var arenaRarity)) processed.ArenaRarity = (int)arenaRarity;
            result.Add(processed);
        }
        result.Sort((a, b) =>
        {
            var c = string.CompareOrdinal(a.Name, b.Name);
            return c != 0 ? c : string.CompareOrdinal(a.OracleId, b.OracleId);
        });
        return result;
    }

    private static ProcessedCard Derive(string oracleId, ScryfallCard card)
    {
        var layout = ParseLayout(card.Layout);
        var faces = new List<FaceData>();
        if (card.CardFaces is { Length: > 0 } scryFaces && layout != Layout.Normal)
        {
            foreach (var f in scryFaces)
            {
                faces.Add(new FaceData
                {
                    Name = f.Name,
                    ManaCost = f.ManaCost ?? "",
                    TypeLine = f.TypeLine ?? "",
                    OracleText = f.OracleText ?? "",
                    Power = ParseStat(f.Power),
                    Toughness = ParseStat(f.Toughness),
                    Colors = Colors.FromList(f.Colors),
                });
            }
        }
        if (faces.Count == 0)
        {
            faces.Add(new FaceData
            {
                Name = card.Name,
                ManaCost = card.ManaCost ?? "",
                TypeLine = card.TypeLine ?? "",
                OracleText = card.OracleText ?? "",
                Power = ParseStat(card.Power),
                Toughness = ParseStat(card.Toughness),
                Colors = Colors.FromList(card.Colors),
            });
        }

        var primary = 0;
        if (layout == Layout.Split && faces.Count > 1)
        {
            var best = int.MaxValue;
            for (var i = 0; i < faces.Count; i++)
            {
                var mv = ManaCost.Parse(faces[i].ManaCost).ManaValue;
                if (mv < best)
                {
                    best = mv;
                    primary = i;
                }
            }
        }
        var primaryFace = faces[primary];
        var primaryCost = ManaCost.Parse(primaryFace.ManaCost);
        var cmc = (int)Math.Ceiling(card.Cmc);
        var effectiveMv = faces.Count > 1 ? primaryCost.ManaValue : cmc;

        var types = TypeLineParser.ParseTypes(primaryFace.TypeLine);
        if (layout is Layout.Transform or Layout.ModalDfc or Layout.ReversibleCard) types |= CardType.HasBackFace;
        var keywords = card.Keywords ?? [];
        if (keywords.Contains("Changeling")) types |= CardType.Changeling;

        var colors = card.Colors is null ? faces.Aggregate(Color.None, (acc, f) => acc | f.Colors) : Colors.FromList(card.Colors);
        var typeLine = card.TypeLine ?? string.Join(" // ", faces.Select(f => f.TypeLine));

        var legality = 0;
        if (card.Legalities is not null)
        {
            foreach (var format in Formats.All)
            {
                if (!card.Legalities.TryGetValue(Formats.Key(format), out var status)) continue;
                if (status == "legal") legality |= Formats.LegalBit(format);
                else if (status == "restricted") legality |= Formats.LegalBit(format) | Formats.RestrictedBit(format);
            }
        }

        return new ProcessedCard
        {
            OracleId = oracleId,
            Name = card.Name,
            PrimaryManaCost = primaryFace.ManaCost,
            Cmc = cmc,
            EffectiveMv = effectiveMv,
            Types = types,
            TypeLine = typeLine,
            Colors = colors,
            Identity = Colors.FromList(card.ColorIdentity),
            Produced = ProducedColors(Colors.FromList(card.ProducedMana), faces.Select(f => f.OracleText), (types & CardType.Land) != 0),
            LegalityMask = legality,
            Rarity = ParseRarity(card.Rarity),
            Power = primaryFace.Power,
            Toughness = primaryFace.Toughness,
            EdhrecRank = card.EdhrecRank ?? 0,
            Layout = layout,
            Faces = faces.ToArray(),
            Keywords = keywords,
            CanonicalPrintingId = card.Id,
            Set = card.Set.ToLowerInvariant(),
            CollectorNumber = card.CollectorNumber,
            ImageSmall = card.ImageUris?.Small ?? card.CardFaces?.FirstOrDefault()?.ImageUris?.Small,
        };
    }

    private static readonly Regex AddColoredSymbol = new(@"\{([WUBRG])\}", RegexOptions.CultureInvariant);
    private static readonly Regex ManaInCost = new(@"\{(?:\d+|[WUBRGCX](?:/[WUBRGP])?)\}", RegexOptions.CultureInvariant);

    /// <summary>
    /// Colors a land's mana abilities give a 60-card deck. Scryfall lists every color that could come out, which overstates
    /// lands that follow a commander (Command Tower: nothing), make one chosen color (Uncharted Haven: no fixing)
    /// or restrict what their colored mana pays for (Cavern of Souls: only the unrestricted part counts).
    /// </summary>
    public static Color ProducedColors(Color listed, IEnumerable<string> oracleTexts, bool isLand)
    {
        const Color all = Color.W | Color.U | Color.B | Color.R | Color.G;
        if (!isLand || (listed & all) == Color.None) return listed;
        var lines = oracleTexts.SelectMany(t => t.Split('\n')).ToArray();
        var text = string.Join('\n', lines);
        if (text.Contains("commander's color identity", StringComparison.Ordinal)) return Color.None;

        // Colors only a paid ability makes ("{1}, {T}: Add one mana of any color") are a filter, not a source.
        var freeColors = Color.None;
        var paidColors = Color.None;
        foreach (var line in lines)
        {
            var add = line.IndexOf("Add ", StringComparison.Ordinal);
            if (add < 0) continue;
            var colon = line.LastIndexOf(':', add);
            var ability = line[add..];
            var made = ability.Contains("any color", StringComparison.Ordinal) ? all : Color.None;
            foreach (Match m in AddColoredSymbol.Matches(ability)) made |= Colors.Parse(m.Groups[1].Value);
            if (colon > 0 && ManaInCost.IsMatch(line[..colon])) paidColors |= made;
            else freeColors |= made;
        }
        listed &= ~(paidColors & ~freeColors);
        if ((listed & all) == Color.None) return listed;

        if (text.Contains("spend this mana only", StringComparison.OrdinalIgnoreCase))
        {
            var free = Color.None;
            foreach (var line in lines)
            {
                var add = line.IndexOf("Add ", StringComparison.Ordinal);
                if (add < 0 || line.Contains("spend this mana only", StringComparison.OrdinalIgnoreCase)) continue;
                var ability = line[add..];
                if (ability.Contains("any color", StringComparison.Ordinal)) free |= all;
                foreach (Match m in AddColoredSymbol.Matches(ability)) free |= Colors.Parse(m.Groups[1].Value);
            }
            return listed & free;
        }

        var fixedColor = lines.Any(l => l.Contains("Add {", StringComparison.Ordinal) && AddColoredSymbol.IsMatch(l[l.IndexOf("Add {", StringComparison.Ordinal)..]));
        if (text.Contains("mana of the chosen color", StringComparison.Ordinal) && !fixedColor && !text.Contains("any color", StringComparison.Ordinal))
            return Color.None;
        return listed;
    }

    public static Layout ParseLayout(string layout) => layout switch
    {
        "normal" => Layout.Normal,
        "split" => Layout.Split,
        "flip" => Layout.Flip,
        "transform" => Layout.Transform,
        "modal_dfc" => Layout.ModalDfc,
        "meld" => Layout.Meld,
        "leveler" => Layout.Leveler,
        "class" => Layout.Class,
        "saga" => Layout.Saga,
        "adventure" => Layout.Adventure,
        "mutate" => Layout.Mutate,
        "prototype" => Layout.Prototype,
        "battle" => Layout.Battle,
        "case" => Layout.Case,
        "prepare" => Layout.Prepare,
        "reversible_card" => Layout.ReversibleCard,
        _ => Layout.Other,
    };

    public static Rarity ParseRarity(string rarity) => rarity switch
    {
        "common" => Rarity.Common,
        "uncommon" => Rarity.Uncommon,
        "rare" => Rarity.Rare,
        "mythic" => Rarity.Mythic,
        "special" => Rarity.Special,
        "bonus" => Rarity.Bonus,
        _ => Rarity.Common,
    };

    /// <summary>-1 when absent, -2 for "*" and other non-numeric values.</summary>
    public static int ParseStat(string? value)
    {
        if (string.IsNullOrEmpty(value)) return -1;
        return int.TryParse(value, out var n) ? n : -2;
    }
}
