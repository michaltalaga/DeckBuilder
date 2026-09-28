using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Feasibility;
using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;
using DeckBuilder.Core.Workflow;

namespace DeckBuilder.Core.Assembly;

public enum DeckRole
{
    Engine = 0,
    Payoff = 1,
    Fuel = 2,
    Support = 3,
    Removal = 4,
    Filler = 5,
    Land = 6,
}

public enum PickKind
{
    Primary = 0,
    Filler = 1,
}

public sealed record QuotaProgress(Quota Quota, int HaveAfter);

public sealed record RunnerUp(Card Card, double Score);

/// <summary>How a card works with the rest of the deck in one theme: a payoff rewarding <paramref name="Count"/> members, or a member rewarded by that many payoffs.</summary>
public sealed record ThemeLinkCount(int Theme, bool Payoff, int Count);

/// <summary>Why one copy of a card was added, with the score parts and the alternatives it beat.</summary>
public sealed class PickExplanation
{
    public required int CopyIndex { get; init; }
    public required PickKind Kind { get; init; }
    public required double Score { get; init; }
    public required double FitPart { get; init; }
    public required double QuotaPart { get; init; }
    public required double CurvePart { get; init; }
    public required double DupPart { get; init; }
    public required int Bucket { get; init; }
    public required bool BucketBelowTarget { get; init; }
    public required IReadOnlyList<QuotaProgress> QuotasAdvanced { get; init; }
    public required IReadOnlyList<RunnerUp> RunnersUp { get; init; }
}

public sealed class DeckEntry
{
    public required Card Card { get; init; }
    public required OwnedCard? Owned { get; init; }
    public required DeckRole Role { get; init; }
    public required double Fit { get; init; }
    public required IReadOnlyList<SelectorHit> Hits { get; init; }
    public int Copies { get; internal set; }
    public List<PickExplanation> Picks { get; } = new();
    /// <summary>The card's links to the other cards of the deck, theme by theme (see <see cref="DeckAssembler.LinkDeck"/>).</summary>
    public IReadOnlyList<ThemeLinkCount> Links { get; internal set; } = [];
    /// <summary>Mana base score for nonbasic lands; 0 for spells.</summary>
    public double LandScore { get; init; }
    public bool IsFiller => Role == DeckRole.Filler;
}

public enum WarningKind
{
    UnmetQuota = 0,
    FillerUsed = 1,
    PaddedWithBasics = 2,
    FewSources = 3,
    NoCandidates = 4,
    /// <summary>A card of a saved list that the format does not allow (any more); Label names it.</summary>
    NotLegal = 5,
    /// <summary>A card outside the deck's colors; Label names it.</summary>
    OffColor = 6,
    /// <summary>More copies of a card than the rules allow; Label names it, Value is the copies, Target the limit.</summary>
    TooManyCopies = 7,
    /// <summary>The list does not have 60 cards; Value is its size.</summary>
    WrongSize = 8,
}

public sealed record DeckWarning(WarningKind Kind, string Label, int Value, int Target);

public sealed class CoherenceResult
{
    public required double Total { get; init; }
    public required double Synergy { get; init; }
    public required double EngineDensity { get; init; }
    public required double CurveFit { get; init; }
    public required double ManaQuality { get; init; }
}

public sealed class Deck
{
    public required AnalysisUnit Unit { get; init; }
    public required FeasibilityResult Feasibility { get; init; }
    public required IReadOnlyList<DeckEntry> Spells { get; init; }
    public required IReadOnlyList<DeckEntry> NonbasicLands { get; init; }
    /// <summary>Basic lands to pull, by color. Includes padding when the pool ran dry.</summary>
    public required IReadOnlyDictionary<Color, int> Basics { get; init; }
    public required IReadOnlyDictionary<Color, Card> BasicCards { get; init; }
    public required int LandCount { get; init; }
    public required int PaddedBasics { get; init; }
    public required double AverageMv { get; init; }
    /// <summary>Copies per mana value bucket 0..5+ among spells.</summary>
    public required int[] Curve { get; init; }
    public required int[] CurveTarget { get; init; }
    /// <summary>Mana sources per color in WUBRG order (basics plus nonbasic lands producing the color).</summary>
    public required int[] Sources { get; init; }
    public required IReadOnlyList<(Quota Quota, int Have)> QuotaStatus { get; init; }
    public required IReadOnlyList<DeckWarning> Warnings { get; init; }
    public CoherenceResult Coherence { get; internal set; } = new() { Total = 0, Synergy = 0, EngineDensity = 0, CurveFit = 0, ManaQuality = 0 };
    /// <summary>Average number of other cards each nonland card works with (member and payoff pairs of a theme, both ways).</summary>
    public double LinksPerCard { get; internal set; }
    /// <summary>0-100 measure of how much the cards work together; ranks the suggestions (see <see cref="DeckAssembler.LinkDeck"/>).</summary>
    public double Synergy { get; internal set; }

    public string Id => Unit.Id;

    public int SpellCopies => Spells.Sum(e => e.Copies);

    public int NonbasicLandCopies => NonbasicLands.Sum(e => e.Copies);

    public int BasicCopies => Basics.Values.Sum();

    public int TotalCards => SpellCopies + NonbasicLandCopies + BasicCopies;

    public int CreatureCopies => Spells.Where(e => e.Card.IsCreature).Sum(e => e.Copies);

    public int NoncreatureCopies => SpellCopies - CreatureCopies;

    public IEnumerable<DeckEntry> Creatures => Spells.Where(e => e.Card.IsCreature);

    public IEnumerable<DeckEntry> Noncreatures => Spells.Where(e => !e.Card.IsCreature);

    public int SourcesFor(Color color)
    {
        var i = Colors.IndexOf(color);
        return i < 0 ? 0 : Sources[i];
    }
}
