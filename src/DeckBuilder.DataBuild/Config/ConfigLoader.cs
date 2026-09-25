using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Tagging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace DeckBuilder.DataBuild.Config;

/// <summary>Everything read from the config folder, validated and compiled into the index meta shapes.</summary>
public sealed class CompiledConfig
{
    public required TagInfo[] Tags { get; init; }
    public required RuleInfo[] Rules { get; init; }
    public required CompiledRule[] CompiledRules { get; init; }
    public required ArchetypeDefinition[] Archetypes { get; init; }
    public required EngineSettings Settings { get; init; }
    public required OracleTagMapEntry[] OracleTagMap { get; init; }
    public required Dictionary<string, int> TagIds { get; init; }
    public required ThemeConfig Themes { get; init; }
}

public static class ConfigLoader
{
    public static CompiledConfig Load(string configDir)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        var tagsPath = Path.Combine(configDir, "tags.yaml");
        var tagsYaml = Read<List<TagYaml>>(deserializer, tagsPath) ?? new List<TagYaml>();

        var tagIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var tags = new List<TagInfo>();
        var rules = new List<RuleInfo>();
        var compiled = new List<CompiledRule>();
        foreach (var tag in tagsYaml)
        {
            if (string.IsNullOrWhiteSpace(tag.Id)) throw new ConfigException($"{tagsPath}: a tag has no id.");
            if (tagIds.ContainsKey(tag.Id)) throw new ConfigException($"{tagsPath}: duplicate tag id '{tag.Id}'.");
            var id = tags.Count;
            tagIds[tag.Id] = id;
            tags.Add(new TagInfo { Id = id, Key = tag.Id, Name = tag.Name.En.Length == 0 ? LocalizedText.Of(tag.Id) : tag.Name, Category = tag.Category });
            foreach (var rule in tag.Rules)
            {
                if (string.IsNullOrWhiteSpace(rule.Id)) throw new ConfigException($"{tagsPath}: tag '{tag.Id}' has a rule without id.");
                var ruleId = rules.Count + 1;
                if (ruleId > IndexDocument.RuleIdMask) throw new ConfigException("Too many rules (max 1023).");
                if (rules.Any(r => r.Key == rule.Id)) throw new ConfigException($"{tagsPath}: duplicate rule id '{rule.Id}'.");
                rules.Add(new RuleInfo { Id = ruleId, TagId = id, Key = rule.Id, Summary = rule.Summary });
                try
                {
                    compiled.Add(RuleCompiler.Compile(rule, ruleId, id));
                }
                catch (ArgumentException ex)
                {
                    throw new ConfigException($"{tagsPath}: rule '{rule.Id}': {ex.Message}");
                }
            }
        }

        foreach (var key in TagKeys.EngineReferenced)
            if (!tagIds.ContainsKey(key)) throw new ConfigException($"{tagsPath}: the engine expects a tag '{key}'.");

        var settingsPath = Path.Combine(configDir, "settings.yaml");
        var settings = File.Exists(settingsPath) ? Read<EngineSettings>(deserializer, settingsPath) ?? new EngineSettings() : new EngineSettings();

        var mapPath = Path.Combine(configDir, "oracle-tag-map.yaml");
        var map = File.Exists(mapPath) ? Read<List<OracleTagMapEntry>>(deserializer, mapPath) ?? new List<OracleTagMapEntry>() : new List<OracleTagMapEntry>();
        foreach (var entry in map)
        {
            if (!tagIds.ContainsKey(entry.Tag)) throw new ConfigException($"{mapPath}: slug '{entry.Slug}' maps to unknown tag '{entry.Tag}'.");
            if (ParseWeight(entry.MinWeight) < 0) throw new ConfigException($"{mapPath}: slug '{entry.Slug}' has unknown minWeight '{entry.MinWeight}'.");
        }

        var archetypes = new List<ArchetypeDefinition>();
        var archDir = Path.Combine(configDir, "archetypes");
        if (Directory.Exists(archDir))
        {
            foreach (var file in Directory.GetFiles(archDir, "*.yaml").OrderBy(f => f, StringComparer.Ordinal))
            {
                var yaml = Read<ArchetypeYaml>(deserializer, file) ?? throw new ConfigException($"{file}: empty archetype file.");
                archetypes.Add(CompileArchetype(yaml, file, tagIds));
            }
        }
        if (archetypes.Select(a => a.Id).Distinct().Count() != archetypes.Count)
            throw new ConfigException("Duplicate archetype ids.");

        var themesPath = Path.Combine(configDir, "themes.yaml");
        var themes = File.Exists(themesPath) ? Read<ThemeConfig>(deserializer, themesPath) ?? new ThemeConfig() : new ThemeConfig();
        foreach (var mechanic in themes.Mechanics)
        {
            if (string.IsNullOrWhiteSpace(mechanic.Id)) throw new ConfigException($"{themesPath}: a mechanic has no id.");
            if (mechanic.Members.Count == 0 || mechanic.Payoffs.Count == 0) throw new ConfigException($"{themesPath}: mechanic '{mechanic.Id}' needs members and payoffs.");
            foreach (var source in mechanic.Members.Concat(mechanic.Payoffs))
                if (source.Tag is not null && !tagIds.ContainsKey(source.Tag)) throw new ConfigException($"{themesPath}: mechanic '{mechanic.Id}' uses unknown tag '{source.Tag}'.");
        }
        if (themes.Mechanics.Select(m => m.Id).Concat(archetypes.Select(a => a.Id)).GroupBy(id => id).Any(g => g.Count() > 1))
            throw new ConfigException($"{themesPath}: a mechanic id repeats an archetype or another mechanic.");

        return new CompiledConfig
        {
            Themes = themes,
            Tags = tags.ToArray(),
            Rules = rules.ToArray(),
            CompiledRules = compiled.ToArray(),
            Archetypes = archetypes.ToArray(),
            Settings = settings,
            OracleTagMap = map.ToArray(),
            TagIds = tagIds,
        };
    }

    public static int ParseWeight(string? weight) => weight?.Trim().ToLowerInvariant() switch
    {
        "very_strong" => 3,
        "strong" => 2,
        "median" => 1,
        "weak" => 0,
        _ => -1,
    };

    private static T? Read<T>(IDeserializer deserializer, string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            return deserializer.Deserialize<T>(reader);
        }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new ConfigException($"{path}: {ex.Message}");
        }
    }

    private static ArchetypeDefinition CompileArchetype(ArchetypeYaml yaml, string file, Dictionary<string, int> tagIds)
    {
        if (string.IsNullOrWhiteSpace(yaml.Id)) throw new ConfigException($"{file}: archetype has no id.");
        var anyCore = string.Equals(yaml.Colors.Core, ColorRule.AnyCore, StringComparison.OrdinalIgnoreCase);
        if (!anyCore && Colors.Count(Colors.Parse(yaml.Colors.Core)) != 1)
            throw new ConfigException($"{file}: colors.core must be a single color letter or \"{ColorRule.AnyCore}\".");
        foreach (var s in yaml.Colors.Secondary)
            if (Colors.Count(Colors.Parse(s)) != 1) throw new ConfigException($"{file}: colors.secondary entry '{s}' is not a color letter.");
        if (yaml.Colors.MaxColors is < 1 or > 3) throw new ConfigException($"{file}: colors.maxColors must be 1..3.");

        var def = new ArchetypeDefinition
        {
            Id = yaml.Id,
            Name = yaml.Name.En.Length == 0 ? LocalizedText.Of(yaml.Id) : yaml.Name,
            Description = yaml.Description ?? new LocalizedText(),
            Colors = new ColorRule
            {
                Core = anyCore ? ColorRule.AnyCore : yaml.Colors.Core.ToUpperInvariant(),
                Secondary = anyCore ? [] : yaml.Colors.Secondary.Select(s => s.ToUpperInvariant()).ToArray(),
                MaxColors = yaml.Colors.MaxColors,
            },
            Engines = yaml.Requirements.Engines.Select(s => CompileSelector(s, file, tagIds)).ToArray(),
            Payoffs = yaml.Requirements.Payoffs.Select(s => CompileSelector(s, file, tagIds)).ToArray(),
            Fuel = yaml.Requirements.Fuel.Select(s => CompileSelector(s, file, tagIds)).ToArray(),
            Support = yaml.Requirements.Support.Select(s => CompileSelector(s, file, tagIds)).ToArray(),
            Avoid = yaml.Requirements.Avoid.Select(s => CompileSelector(s, file, tagIds)).ToArray(),
            Quotas = yaml.Quotas.Select(q => new Quota { Match = CompileSelector(q, file, tagIds), Min = q.Min, Priority = q.Priority }).ToArray(),
            Curve = yaml.Curve.Select(kv => new CurveTarget { Bucket = kv.Key, Count = kv.Value }).ToArray(),
            Lands = yaml.Lands,
            Weights = yaml.Weights ?? new AssemblyWeights(),
            LandPreference = yaml.LandPreference is null ? null : CompileSelector(yaml.LandPreference, file, tagIds),
            LandPreferenceBonus = yaml.LandPreferenceBonus ?? 5,
        };
        if (yaml.LandGate is { } gate)
        {
            def.LandGate = CompileSelector(new SelectorYaml { Tag = gate.Tag, Subtype = gate.Subtype, Type = "Land" }, file, tagIds);
            def.LandGateMinCopies = gate.MinCopies;
        }
        foreach (var t in def.Curve)
            if (Core.Assembly.DeckAssembler.ParseBucket(t.Bucket) < 0) throw new ConfigException($"{file}: curve bucket '{t.Bucket}' is not 0..5 or 5+.");
        if (def.Lands.Min > def.Lands.Max || def.Lands.Min < 0 || def.Lands.Max > 40) throw new ConfigException($"{file}: lands range is invalid.");
        return def;
    }

    private static Selector CompileSelector(SelectorYaml s, string file, Dictionary<string, int> tagIds)
    {
        var selector = new Selector
        {
            Tag = s.Tag,
            Role = s.Role,
            Type = s.Type,
            Subtype = s.Subtype,
            MvMin = s.MvMin,
            MvMax = s.MvMax,
            Weight = s.Weight,
            MinCards = s.MinCards,
            HardExclude = s.HardExclude,
        };
        if (s.Tag is not null)
        {
            if (!tagIds.TryGetValue(s.Tag, out var id)) throw new ConfigException($"{file}: unknown tag '{s.Tag}'.");
            selector.TagId = id;
        }
        if (s.Role is not null && Enum.TryParse<Core.Feasibility.SelectorGroup>(s.Role, ignoreCase: true, out var group) && group != Core.Feasibility.SelectorGroup.Avoid)
        {
            selector.Group = group.ToString().ToLowerInvariant();
            selector.Role = null;
        }
        else if (s.Role is not null && !Enum.TryParse<Role>(s.Role, ignoreCase: true, out _))
        {
            throw new ConfigException($"{file}: unknown role '{s.Role}'.");
        }
        if (s.Type is not null && !Enum.TryParse<CardType>(s.Type, ignoreCase: true, out _)) throw new ConfigException($"{file}: unknown type '{s.Type}'.");
        if (s.Tag is null && selector.Role is null && selector.Group is null && s.Type is null && s.Subtype is null && s.MvMin is null && s.MvMax is null)
            throw new ConfigException($"{file}: a selector has no conditions.");
        return selector;
    }
}
