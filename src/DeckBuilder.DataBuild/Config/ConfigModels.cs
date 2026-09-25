using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Model;

namespace DeckBuilder.DataBuild.Config;

public sealed class TagYaml
{
    public string Id { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public string Category { get; set; } = "utility";
    public List<RuleYaml> Rules { get; set; } = new();
}

public sealed class RuleYaml
{
    public string Id { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<ConditionYaml>? Any { get; set; }
    public List<ConditionYaml>? All { get; set; }
    public List<ConditionYaml>? Not { get; set; }
    public RangeYaml? Mv { get; set; }
    public RangeYaml? Power { get; set; }
    /// <summary>any | all | front</summary>
    public string Faces { get; set; } = "any";
}

public sealed class ConditionYaml
{
    public string? Oracle { get; set; }
    public string? Type { get; set; }
    public string? Keyword { get; set; }
    public string? Subtype { get; set; }
    public bool? HasX { get; set; }
    public RangeYaml? Mv { get; set; }
    public RangeYaml? Power { get; set; }
    public RangeYaml? Produces { get; set; }
}

public sealed class RangeYaml
{
    public int? Min { get; set; }
    public int? Max { get; set; }
}

public class SelectorYaml
{
    public string? Tag { get; set; }
    public string? Role { get; set; }
    public string? Type { get; set; }
    public string? Subtype { get; set; }
    public int? MvMin { get; set; }
    public int? MvMax { get; set; }
    public double Weight { get; set; } = 1.0;
    public int MinCards { get; set; }
    public bool HardExclude { get; set; }
}

public sealed class QuotaYaml : SelectorYaml
{
    public int Min { get; set; }
    public int Priority { get; set; } = 1;
}

public sealed class LandGateYaml
{
    public string? Tag { get; set; }
    public string? Subtype { get; set; }
    public int MinCopies { get; set; }
}

public sealed class RequirementsYaml
{
    public List<SelectorYaml> Engines { get; set; } = new();
    public List<SelectorYaml> Payoffs { get; set; } = new();
    public List<SelectorYaml> Fuel { get; set; } = new();
    public List<SelectorYaml> Support { get; set; } = new();
    public List<SelectorYaml> Avoid { get; set; } = new();
}

public sealed class ColorsYaml
{
    public string Core { get; set; } = "";
    public List<string> Secondary { get; set; } = new();
    public int MaxColors { get; set; } = 2;
}

public sealed class ArchetypeYaml
{
    public string Id { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText? Description { get; set; }
    public ColorsYaml Colors { get; set; } = new();
    public RequirementsYaml Requirements { get; set; } = new();
    public List<QuotaYaml> Quotas { get; set; } = new();
    public Dictionary<string, int> Curve { get; set; } = new();
    public LandRange Lands { get; set; } = new();
    public AssemblyWeights? Weights { get; set; }
    public SelectorYaml? LandPreference { get; set; }
    public double? LandPreferenceBonus { get; set; }
    public LandGateYaml? LandGate { get; set; }
}

public sealed class OracleTagMapEntry
{
    public string Slug { get; set; } = "";
    public string Tag { get; set; } = "";
    public bool IncludeChildren { get; set; }
    /// <summary>very_strong | strong | median | weak</summary>
    public string MinWeight { get; set; } = "median";
}

public sealed class ConfigException : Exception
{
    public ConfigException(string message) : base(message) { }
}

/// <summary>config/themes.yaml: how themes are derived from card data, and the mechanics that need their cards spelled out.</summary>
public sealed class ThemeConfig
{
    public ThemeSettings Settings { get; set; } = new();
    public List<string> Skip { get; set; } = new();
    public Dictionary<string, LocalizedText> Names { get; set; } = new(StringComparer.Ordinal);
    public List<string> Tokens { get; set; } = new();
    public List<MechanicYaml> Mechanics { get; set; } = new();
}

public sealed class ThemeSettings
{
    public int MinMembers { get; set; } = 15;
    public int MinPayoffs { get; set; } = 3;
    public int DeckMembers { get; set; } = 8;
    public int DeckPayoffs { get; set; } = 2;
    public int MemberQuota { get; set; } = 14;
    /// <summary>Members a tribe deck aims for: a tribe wants more of its own than a mechanic needs enablers.</summary>
    public int TribeQuota { get; set; } = 20;
    public int PayoffQuota { get; set; } = 4;
    public int MinTaggerCards { get; set; } = 15;
    public Dictionary<string, int> Curve { get; set; } = new() { ["1"] = 4, ["2"] = 10, ["3"] = 9, ["4"] = 7, ["5+"] = 4 };
    public LandRange Lands { get; set; } = new();
}

public sealed class MechanicYaml
{
    public string Id { get; set; } = "";
    public LocalizedText Name { get; set; } = new();
    public LocalizedText Description { get; set; } = new();
    /// <summary>What the members are called in summaries and card reasons, e.g. "token makers".</summary>
    public LocalizedText MemberLabel { get; set; } = new();
    public List<ThemeSourceYaml> Members { get; set; } = new();
    public List<ThemeSourceYaml> Payoffs { get; set; } = new();
}

/// <summary>One way a card joins a mechanic: one of our tags, a Scryfall Tagger slug (with its child tags), a keyword or a type line word.</summary>
public sealed class ThemeSourceYaml
{
    public string? Tag { get; set; }
    public string? Tagger { get; set; }
    public string? Keyword { get; set; }
    public string? Type { get; set; }
}
