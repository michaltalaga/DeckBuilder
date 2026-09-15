using System.Text;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Config;

namespace DeckBuilder.DataBuild.Tagging;

public enum FaceMode
{
    Any = 0,
    All = 1,
    Front = 2,
}

public sealed class CompiledCondition
{
    public Regex? Oracle { get; init; }
    public Regex? Type { get; init; }
    public string? Keyword { get; init; }
    public string? Subtype { get; init; }
    public bool? HasX { get; init; }
    public int? MvMin { get; init; }
    public int? MvMax { get; init; }
    public int? PowerMin { get; init; }
    public int? PowerMax { get; init; }
    public int? ProducesMin { get; init; }
    public int? ProducesMax { get; init; }
}

public sealed class CompiledRule
{
    public required int Id { get; init; }
    public required int TagId { get; init; }
    public required string Key { get; init; }
    public required CompiledCondition[] Any { get; init; }
    public required CompiledCondition[] All { get; init; }
    public required CompiledCondition[] Not { get; init; }
    public int? MvMin { get; init; }
    public int? MvMax { get; init; }
    public int? PowerMin { get; init; }
    public int? PowerMax { get; init; }
    public FaceMode Faces { get; init; }
}

/// <summary>One face prepared for rule evaluation.</summary>
public sealed class FaceText
{
    public required string Oracle { get; init; }
    public required string TypeLine { get; init; }
    public required string[] Subtypes { get; init; }
    public required int Mv { get; init; }
    public required bool HasX { get; init; }
    public required int Power { get; init; }
}

public sealed class TaggableCard
{
    public required FaceText[] Faces { get; init; }
    public required string[] Keywords { get; init; }
    public required int EffectiveMv { get; init; }
    public required int Power { get; init; }
    public required int ProducedColors { get; init; }
    public required bool Changeling { get; init; }
}

public static class RuleCompiler
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public static CompiledRule Compile(RuleYaml rule, int id, int tagId)
    {
        var faces = rule.Faces.Trim().ToLowerInvariant() switch
        {
            "any" => FaceMode.Any,
            "all" => FaceMode.All,
            "front" => FaceMode.Front,
            _ => throw new ArgumentException($"faces must be any, all or front (got '{rule.Faces}')."),
        };
        var any = (rule.Any ?? new List<ConditionYaml>()).Select(CompileCondition).ToArray();
        var all = (rule.All ?? new List<ConditionYaml>()).Select(CompileCondition).ToArray();
        var not = (rule.Not ?? new List<ConditionYaml>()).Select(CompileCondition).ToArray();
        if (any.Length == 0 && all.Length == 0) throw new ArgumentException("a rule needs at least one 'any' or 'all' condition.");
        return new CompiledRule
        {
            Id = id,
            TagId = tagId,
            Key = rule.Id,
            Any = any,
            All = all,
            Not = not,
            MvMin = rule.Mv?.Min,
            MvMax = rule.Mv?.Max,
            PowerMin = rule.Power?.Min,
            PowerMax = rule.Power?.Max,
            Faces = faces,
        };
    }

    private static CompiledCondition CompileCondition(ConditionYaml c)
    {
        if (c.Oracle is null && c.Type is null && c.Keyword is null && c.Subtype is null && c.HasX is null && c.Mv is null && c.Power is null && c.Produces is null)
            throw new ArgumentException("a condition has no fields.");
        return new CompiledCondition
        {
            Oracle = c.Oracle is null ? null : new Regex(c.Oracle, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline, Timeout),
            Type = c.Type is null ? null : new Regex(c.Type, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, Timeout),
            Keyword = c.Keyword?.Trim().ToLowerInvariant(),
            Subtype = c.Subtype?.Trim(),
            HasX = c.HasX,
            MvMin = c.Mv?.Min,
            MvMax = c.Mv?.Max,
            PowerMin = c.Power?.Min,
            PowerMax = c.Power?.Max,
            ProducesMin = c.Produces?.Min,
            ProducesMax = c.Produces?.Max,
        };
    }
}

/// <summary>Evaluates compiled rules against a card; returns one hit per rule that fires.</summary>
public sealed class RuleTagger
{
    private readonly CompiledRule[] _rules;

    public RuleTagger(IEnumerable<CompiledRule> rules)
    {
        _rules = rules.ToArray();
    }

    public List<CompiledRule> Evaluate(TaggableCard card)
    {
        var hits = new List<CompiledRule>();
        foreach (var rule in _rules)
        {
            if (rule.MvMin is { } mvMin && card.EffectiveMv < mvMin) continue;
            if (rule.MvMax is { } mvMax && card.EffectiveMv > mvMax) continue;
            if (rule.PowerMin is { } pMin && card.Power < pMin) continue;
            if (rule.PowerMax is { } pMax && card.Power > pMax) continue;

            bool fired;
            switch (rule.Faces)
            {
                case FaceMode.Front:
                    fired = card.Faces.Length > 0 && FaceMatches(rule, card, card.Faces[0]);
                    break;
                case FaceMode.All:
                    fired = card.Faces.Length > 0 && card.Faces.All(f => FaceMatches(rule, card, f));
                    break;
                default:
                    fired = card.Faces.Any(f => FaceMatches(rule, card, f));
                    break;
            }
            if (fired) hits.Add(rule);
        }
        return hits;
    }

    private static bool FaceMatches(CompiledRule rule, TaggableCard card, FaceText face)
    {
        foreach (var c in rule.All) if (!Holds(c, card, face)) return false;
        foreach (var c in rule.Not) if (Holds(c, card, face)) return false;
        if (rule.Any.Length == 0) return true;
        foreach (var c in rule.Any) if (Holds(c, card, face)) return true;
        return false;
    }

    private static bool Holds(CompiledCondition c, TaggableCard card, FaceText face)
    {
        if (c.Oracle is not null && !c.Oracle.IsMatch(face.Oracle)) return false;
        if (c.Type is not null && !c.Type.IsMatch(face.TypeLine)) return false;
        if (c.Keyword is not null && !card.Keywords.Contains(c.Keyword)) return false;
        if (c.Subtype is not null && !(card.Changeling || face.Subtypes.Contains(c.Subtype, StringComparer.OrdinalIgnoreCase))) return false;
        if (c.HasX is { } x && face.HasX != x) return false;
        if (c.MvMin is { } mvMin && face.Mv < mvMin) return false;
        if (c.MvMax is { } mvMax && face.Mv > mvMax) return false;
        if (c.PowerMin is { } pMin && face.Power < pMin) return false;
        if (c.PowerMax is { } pMax && face.Power > pMax) return false;
        if (c.ProducesMin is { } prMin && card.ProducedColors < prMin) return false;
        if (c.ProducesMax is { } prMax && card.ProducedColors > prMax) return false;
        return true;
    }
}

/// <summary>Oracle text preprocessing: reminder text removed, the card's own name replaced by "~", lower case.</summary>
public static class OracleTextProcessor
{
    private static readonly Regex Reminder = new(@"\s*\([^)]*\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Spaces = new(@"[ \t]+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    /// <summary>Current Oracle templating refers to the card itself as "this creature", "this permanent", "this land", …</summary>
    private static readonly Regex SelfReference = new(@"\bthis (creature|permanent|land|artifact|enchantment|aura|equipment|vehicle|planeswalker|battle|saga|class|token|card)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Process(string? oracleText, string faceName, string? fullName)
    {
        if (string.IsNullOrEmpty(oracleText)) return "";
        var text = Reminder.Replace(oracleText, "");
        text = ReplaceName(text, fullName);
        text = ReplaceName(text, faceName);
        var comma = faceName.IndexOf(',');
        if (comma > 0) text = ReplaceName(text, faceName[..comma]);
        text = text.Replace("’", "'");
        text = Spaces.Replace(text, " ");
        var sb = new StringBuilder(text.Length);
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(trimmed);
        }
        return SelfReference.Replace(sb.ToString().ToLowerInvariant(), "~");
    }

    private static string ReplaceName(string text, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains("//")) return text;
        return text.Replace(name, "~", StringComparison.Ordinal);
    }
}
