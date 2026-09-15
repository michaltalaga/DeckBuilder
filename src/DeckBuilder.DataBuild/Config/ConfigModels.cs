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
