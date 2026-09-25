using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Archetypes;

/// <summary>Compiled archetype definition as shipped in the index meta file.</summary>
public sealed class ArchetypeDefinition
{
    public string Id { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText Description { get; set; } = new();
    public ColorRule Colors { get; set; } = new();
    public Selector[] Engines { get; set; } = [];
    public Selector[] Payoffs { get; set; } = [];
    public Selector[] Fuel { get; set; } = [];
    public Selector[] Support { get; set; } = [];
    public Selector[] Avoid { get; set; } = [];
    public Quota[] Quotas { get; set; } = [];
    public CurveTarget[] Curve { get; set; } = [];
    public LandRange Lands { get; set; } = new();
    public AssemblyWeights Weights { get; set; } = new();
    /// <summary>Extra score for lands matching this selector when building the mana base (e.g. Gates).</summary>
    public Selector? LandPreference { get; set; }
    public double LandPreferenceBonus { get; set; } = 5;
    /// <summary>Feasibility gate on owned lands (e.g. at least 8 Gate copies).</summary>
    public Selector? LandGate { get; set; }
    public int LandGateMinCopies { get; set; }

    /// <summary>A theme derived from card data (tribes, card types, keywords, tokens, mechanics); null for the plans in config/archetypes.</summary>
    public ThemeInfo? Theme { get; set; }

    /// <summary>Column of the rated fit in <see cref="Model.Card.Fit"/>, or -1 when cards carry no fit for it (every theme); set when the index loads.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int FitColumn { get; set; } = -1;
}

/// <summary>What a theme deck is built around: the cards that are the theme (members) and the cards that reward it (payoffs).</summary>
public sealed class ThemeInfo
{
    /// <summary>typal, type, keyword, token or mechanic.</summary>
    public string Kind { get; set; } = "";
    public string MemberTag { get; set; } = "";
    public string PayoffTag { get; set; } = "";
    /// <summary>How deck summaries name the members and payoffs, e.g. "Vampires" and "payoffs".</summary>
    public LocalizedText Members { get; set; } = new();
    public LocalizedText Payoffs { get; set; } = new();
}

public sealed class ColorRule
{
    /// <summary>The <see cref="Core"/> of a strategy built in every color and every combination up to <see cref="MaxColors"/>.</summary>
    public const string AnyCore = "any";

    /// <summary>Single color letter, e.g. "B", or <see cref="AnyCore"/>.</summary>
    public string Core { get; set; } = "";
    public string[] Secondary { get; set; } = [];
    public int MaxColors { get; set; } = 2;

    public bool IsAnyCore => string.Equals(Core, AnyCore, StringComparison.OrdinalIgnoreCase);

    /// <summary>The core color; none for <see cref="AnyCore"/> strategies, whose colors all count as core.</summary>
    public Color CoreColor => IsAnyCore ? Color.None : Model.Colors.Parse(Core);
    public Color SecondaryColors => Model.Colors.Parse(string.Concat(Secondary));
}

/// <summary>A conjunction of card conditions. Every non-null condition must hold.</summary>
public sealed class Selector
{
    public string? Tag { get; set; }
    /// <summary>Resolved tag id; -1 when <see cref="Tag"/> is null.</summary>
    public int TagId { get; set; } = -1;
    public string? Role { get; set; }
    /// <summary>Archetype-relative group (engine, payoff, fuel, support): matches candidates with a hit in that group. Only meaningful in quotas.</summary>
    public string? Group { get; set; }
    public string? Type { get; set; }
    public string? Subtype { get; set; }
    public int? MvMin { get; set; }
    public int? MvMax { get; set; }
    public double Weight { get; set; }
    /// <summary>Minimum distinct cards required for an engine gate.</summary>
    public int MinCards { get; set; }
    public bool HardExclude { get; set; }

    /// <summary>Stable label for explanations, e.g. "tag:sac-outlet" or "subtype:Elf".</summary>
    public string Label
    {
        get
        {
            var parts = new List<string>(3);
            if (Tag is not null) parts.Add("tag:" + Tag);
            if (Role is not null) parts.Add("role:" + Role);
            if (Group is not null) parts.Add("group:" + Group);
            if (Type is not null) parts.Add("type:" + Type);
            if (Subtype is not null) parts.Add("subtype:" + Subtype);
            if (MvMax is not null) parts.Add("mv<=" + MvMax);
            if (MvMin is not null) parts.Add("mv>=" + MvMin);
            return parts.Count == 0 ? "any" : string.Join("+", parts);
        }
    }

    private Role? _role;
    private CardType? _type;

    public bool Matches(Card card)
    {
        if (TagId >= 0 && !card.HasTag(TagId)) return false;
        if (Role is not null)
        {
            _role ??= Enum.TryParse<Role>(Role, ignoreCase: true, out var r) ? r : Model.Role.None;
            if ((card.Roles & _role.Value) == 0) return false;
        }
        if (Type is not null)
        {
            _type ??= Enum.TryParse<CardType>(Type, ignoreCase: true, out var t) ? t : CardType.None;
            if ((card.Types & _type.Value) == 0) return false;
        }
        if (Subtype is not null && !card.HasSubtype(Subtype)) return false;
        if (MvMin is not null && card.EffectiveMv < MvMin) return false;
        if (MvMax is not null && card.EffectiveMv > MvMax) return false;
        return true;
    }
}

public sealed class Quota
{
    public Selector Match { get; set; } = new();
    public int Min { get; set; }
    public int Priority { get; set; } = 1;
    public string Key => Match.Label;
}

public sealed class CurveTarget
{
    /// <summary>"0", "1", "2", "3", "4" or "5+".</summary>
    public string Bucket { get; set; } = "";
    public int Count { get; set; }
}

public sealed class LandRange
{
    public int Min { get; set; } = 22;
    public int Max { get; set; } = 24;
    /// <summary>Most lands that always enter tapped; -1 uses the engine default. Preferred lands (Gates) do not count.</summary>
    public int MaxTapped { get; set; } = -1;
}

public sealed class AssemblyWeights
{
    public double Archetype { get; set; } = 1.0;
    public double Quota { get; set; } = 1.5;
    public double Curve { get; set; } = 0.8;
    public double Dup { get; set; } = 0.1;
    public double SecondaryDoublePip { get; set; } = -1.0;
}
