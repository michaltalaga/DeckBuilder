using System.Text.RegularExpressions;
using DeckBuilder.Core.Archetypes;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Config;

namespace DeckBuilder.DataBuild.Themes;

public sealed class ThemeBuildResult
{
    /// <summary>Two tags per theme (members, payoffs), numbered after the config tags.</summary>
    public required List<TagInfo> Tags { get; init; }
    /// <summary>The provenance rules of theme tags, numbered after the config rules.</summary>
    public required List<RuleInfo> Rules { get; init; }
    public required List<ArchetypeDefinition> Archetypes { get; init; }
}

/// <summary>
/// Derives deck themes from card data: every creature type (typal), Scryfall Tagger synergy tags whose subject is a card type,
/// a keyword or a token, and the mechanics of config/themes.yaml. Tags the cards and returns one archetype per theme.
/// </summary>
public static class ThemeBuilder
{
    private static readonly Regex CapitalWord = new(@"(?<![\w-])([A-Z][a-z]+)(?![\w-])", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, string> IrregularPlurals = new(StringComparer.Ordinal)
    {
        ["Elf"] = "Elves", ["Dwarf"] = "Dwarves", ["Wolf"] = "Wolves", ["Werewolf"] = "Werewolves", ["Mouse"] = "Mice",
        ["Fungus"] = "Fungi", ["Ox"] = "Oxen", ["Cyclops"] = "Cyclopes", ["Homunculus"] = "Homunculi", ["Octopus"] = "Octopuses",
        ["Merfolk"] = "Merfolk", ["Treefolk"] = "Treefolk", ["Kithkin"] = "Kithkin", ["Moonfolk"] = "Moonfolk", ["Sheep"] = "Sheep",
        ["Fish"] = "Fish", ["Squid"] = "Squid", ["Elk"] = "Elk", ["Djinn"] = "Djinn", ["Samurai"] = "Samurai", ["Ninja"] = "Ninjas",
        ["Thopter"] = "Thopters", ["Leech"] = "Leeches", ["Fox"] = "Foxes", ["Sphinx"] = "Sphinxes", ["Aurochs"] = "Aurochs",
        ["Starfish"] = "Starfish", ["Jellyfish"] = "Jellyfish", ["Kor"] = "Kor", ["Vedalken"] = "Vedalken", ["Aetherborn"] = "Aetherborn",
    };

    private sealed class Theme
    {
        public required string Id { get; init; }
        public required string Kind { get; init; }
        public required LocalizedText Name { get; init; }
        public required LocalizedText Description { get; init; }
        public required LocalizedText MemberTagName { get; init; }
        public required LocalizedText PayoffTagName { get; init; }
        public required LocalizedText MembersLabel { get; init; }
        public Dictionary<int, (int Rule, TagSource Source)> Members { get; } = new();
        public Dictionary<int, (int Rule, TagSource Source)> Payoffs { get; } = new();
    }

    private sealed record Rules(int CreatureType, int TokenMaker, int NamesType, int CardType, int Keyword, int Tag);

    public static ThemeBuildResult Build(IReadOnlyList<ProcessedCard> cards, CompiledConfig config, TaggerIndex? tagger, ThemeSettings? settingsOverride = null)
    {
        var settings = settingsOverride ?? config.Themes.Settings;
        var ruleInfos = new List<RuleInfo>();
        int Rule(string key, string summary)
        {
            var id = config.Rules.Length + ruleInfos.Count + 1;
            if (id > IndexDocument.RuleIdMask) throw new InvalidOperationException("Too many rules (max 1023).");
            ruleInfos.Add(new RuleInfo { Id = id, TagId = -1, Key = key, Summary = summary });
            return id;
        }
        var rules = new Rules(
            Rule("theme-creature-type", "creature type on the type line"),
            Rule("theme-token-maker", "makes the token"),
            Rule("theme-names-type", "rules text names the creature type"),
            Rule("theme-card-type", "card type on the type line"),
            Rule("theme-keyword", "has the keyword"),
            Rule("theme-tag", "tagged for the theme"));

        var texts = cards.Select(TextOf).ToArray();
        var byOracle = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < cards.Count; i++) byOracle.TryAdd(cards[i].OracleId, i);

        var themes = new List<Theme>();
        themes.AddRange(Typal(cards, texts, tagger, byOracle, rules));
        if (tagger is not null) themes.AddRange(Synergies(cards, texts, tagger, byOracle, config.Themes, settings, rules));
        themes.AddRange(Mechanics(cards, tagger, byOracle, config, rules));

        var taken = new HashSet<string>(config.Archetypes.Select(a => a.Id), StringComparer.Ordinal);
        var tags = new List<TagInfo>();
        var archetypes = new List<ArchetypeDefinition>();
        config.TagIds.TryGetValue(TagKeys.CardDraw, out var cardDraw);
        config.TagIds.TryGetValue(TagKeys.BoardWipe, out var boardWipe);
        foreach (var theme in themes)
        {
            if (theme.Members.Count < settings.MinMembers || theme.Payoffs.Count < settings.MinPayoffs || !taken.Add(theme.Id)) continue;
            var memberId = config.Tags.Length + tags.Count;
            tags.Add(new TagInfo { Id = memberId, Key = "theme:" + theme.Id, Name = theme.MemberTagName, Category = "theme" });
            var payoffId = memberId + 1;
            tags.Add(new TagInfo { Id = payoffId, Key = "theme:" + theme.Id + ":payoff", Name = theme.PayoffTagName, Category = "theme" });
            foreach (var (i, hit) in theme.Members) cards[i].Tags.Add(new TagHit(memberId, hit.Source == TagSource.Tagger ? 0 : hit.Rule, hit.Source));
            foreach (var (i, hit) in theme.Payoffs) cards[i].Tags.Add(new TagHit(payoffId, hit.Source == TagSource.Tagger ? 0 : hit.Rule, hit.Source));
            archetypes.Add(Archetype(theme, cards, memberId, payoffId, cardDraw, boardWipe, settings));
        }
        return new ThemeBuildResult { Tags = tags, Rules = ruleInfos, Archetypes = archetypes };
    }

    /// <summary>Every creature type: its creatures (changelings too) and token makers are members; cards naming it are payoffs.</summary>
    private static IEnumerable<Theme> Typal(IReadOnlyList<ProcessedCard> cards, string[] texts, TaggerIndex? tagger, Dictionary<string, int> byOracle, Rules rules)
    {
        var themes = new Dictionary<string, Theme>(StringComparer.Ordinal);
        Theme Get(string type) => themes.TryGetValue(type, out var t) ? t : themes[type] = new Theme
        {
            Id = "typal-" + type.ToLowerInvariant(),
            Kind = "typal",
            Name = LocalizedText.Of(Plural(type)),
            Description = new LocalizedText { En = $"{Plural(type)} and the cards that reward playing them.", Pl = $"Stwory typu {type} i karty, które je nagradzają." },
            MemberTagName = LocalizedText.Of(type),
            PayoffTagName = new LocalizedText { En = $"{type} payoff", Pl = $"nagroda: {type}" },
            MembersLabel = LocalizedText.Of(Plural(type)),
        };

        // Creature types are subtypes found on more creatures than other cards: Food, Equipment or Saga creatures exist,
        // but those subtypes are not tribes. Kindred spells join the tribes they name, not their spell subtypes (Aura).
        var onCreatures = new Dictionary<string, int>(StringComparer.Ordinal);
        var onOthers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in cards)
            foreach (var face in card.Faces)
            {
                if (IsKindred(face.TypeLine)) continue;
                var counts = IsCreature(face.TypeLine) ? onCreatures : onOthers;
                foreach (var type in TypeLineParser.ParseSubtypes(face.TypeLine)) counts[type] = counts.GetValueOrDefault(type) + 1;
            }
        var creatureTypes = onCreatures.Where(kv => kv.Value > onOthers.GetValueOrDefault(kv.Key)).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < cards.Count; i++)
            foreach (var face in cards[i].Faces)
                if (IsCreature(face.TypeLine) || IsKindred(face.TypeLine))
                    foreach (var type in TypeLineParser.ParseSubtypes(face.TypeLine))
                        if (type.Length > 1 && char.IsUpper(type[0]) && creatureTypes.Contains(type)) Get(type).Members.TryAdd(i, (rules.CreatureType, TagSource.Rule));

        for (var i = 0; i < cards.Count; i++)
            if (cards[i].Keywords.Contains("Changeling") && (cards[i].Types & CardType.Creature) != 0)
                foreach (var t in themes.Values) t.Members.TryAdd(i, (rules.CreatureType, TagSource.Rule));

        var forms = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in themes.Keys)
        {
            forms.TryAdd(type, type);
            forms.TryAdd(Plural(type), type);
        }
        for (var i = 0; i < cards.Count; i++)
        {
            foreach (var sentence in texts[i].Split(['.', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var makesToken = sentence.Contains("create", StringComparison.OrdinalIgnoreCase) && sentence.Contains("token", StringComparison.OrdinalIgnoreCase);
                foreach (Match m in CapitalWord.Matches(sentence))
                {
                    if (!forms.TryGetValue(m.Groups[1].Value, out var type)) continue;
                    if (makesToken) themes[type].Members.TryAdd(i, (rules.TokenMaker, TagSource.Rule));
                    else themes[type].Payoffs.TryAdd(i, (rules.NamesType, TagSource.Rule));
                }
            }
        }

        if (tagger is not null)
            foreach (var (type, theme) in themes)
                foreach (var oracle in tagger.Oracles("typal-" + type.ToLowerInvariant(), withChildren: false))
                    if (byOracle.TryGetValue(oracle, out var i) && !theme.Payoffs.ContainsKey(i)) theme.Payoffs[i] = (0, TagSource.Tagger);

        return themes.Values.OrderBy(t => t.Id, StringComparer.Ordinal);
    }

    /// <summary>Tagger "synergy-x" tags give payoffs; members are the cards of type x, with keyword x, or that make x tokens.</summary>
    private static IEnumerable<Theme> Synergies(IReadOnlyList<ProcessedCard> cards, string[] texts, TaggerIndex tagger, Dictionary<string, int> byOracle, ThemeConfig config, ThemeSettings settings, Rules rules)
    {
        var skip = new HashSet<string>(config.Skip, StringComparer.Ordinal);
        foreach (var m in config.Mechanics) skip.Add(m.Id);
        var keywords = new HashSet<string>(cards.SelectMany(c => c.Keywords).Select(k => k.ToLowerInvariant()), StringComparer.Ordinal);
        var typeWords = new HashSet<string>(cards.SelectMany(c => TypeWords(c.TypeLine)), StringComparer.Ordinal);

        foreach (var slug in tagger.Slugs.Where(s => s.StartsWith("synergy-", StringComparison.Ordinal)).OrderBy(s => s, StringComparer.Ordinal))
        {
            var subject = slug["synergy-".Length..];
            if (skip.Contains(subject) || tagger.Count(slug) < settings.MinTaggerCards) continue;
            var words = subject.Split('-');
            string kind;
            Func<int, bool> isMember;
            int rule;
            if (config.Tokens.Contains(subject))
            {
                kind = "token";
                var word = Capitalize(subject);
                isMember = i => texts[i].Split(['.', '\n']).Any(s => s.Contains("create", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(s, $@"\b{word}\b"));
                rule = rules.TokenMaker;
            }
            else if (keywords.Contains(subject.Replace('-', ' ')))
            {
                kind = "keyword";
                var keyword = subject.Replace('-', ' ');
                isMember = i => cards[i].Keywords.Any(k => string.Equals(k, keyword, StringComparison.OrdinalIgnoreCase));
                rule = rules.Keyword;
            }
            else if (words.All(typeWords.Contains))
            {
                kind = "type";
                isMember = i => { var w = TypeWords(cards[i].TypeLine).ToHashSet(StringComparer.Ordinal); return words.All(w.Contains); };
                rule = rules.CardType;
            }
            else continue;

            var name = config.Names.TryGetValue(subject, out var n) ? n : LocalizedText.Of(kind == "type" ? Plural(Capitalize(subject.Replace('-', ' '))) : Capitalize(subject.Replace('-', ' ')));
            var lower = name.En.ToLowerInvariant();
            var theme = new Theme
            {
                Id = subject,
                Kind = kind,
                Name = name,
                Description = kind switch
                {
                    "token" => new LocalizedText { En = $"Make {name.En} tokens and play the cards that use them.", Pl = $"Twórz żetony ({name.Pl}) i graj karty, które z nich korzystają." },
                    "keyword" => new LocalizedText { En = $"Creatures with {subject.Replace('-', ' ')} and the cards that reward them.", Pl = $"Stwory z umiejętnością {subject.Replace('-', ' ')} i karty, które je nagradzają." },
                    _ => new LocalizedText { En = $"{name.En} and the cards that get better with them.", Pl = $"{name.Pl} i karty, które na nich zyskują." },
                },
                MemberTagName = kind == "token" ? new LocalizedText { En = $"makes {name.En}", Pl = $"tworzy: {name.Pl}" } : name,
                PayoffTagName = new LocalizedText { En = $"{name.En} payoff", Pl = $"nagroda: {name.Pl}" },
                MembersLabel = kind switch
                {
                    "token" => new LocalizedText { En = $"{lower} makers", Pl = $"tworzą: {name.Pl}" },
                    "keyword" => new LocalizedText { En = $"with {subject.Replace('-', ' ')}", Pl = $"z {subject.Replace('-', ' ')}" },
                    _ => name,
                },
            };
            for (var i = 0; i < cards.Count; i++)
                if (isMember(i)) theme.Members[i] = (rule, TagSource.Rule);
            foreach (var oracle in tagger.Oracles(slug, withChildren: false))
                if (byOracle.TryGetValue(oracle, out var i)) theme.Payoffs.TryAdd(i, (0, TagSource.Tagger));
            yield return theme;
        }
    }

    /// <summary>The mechanics of config/themes.yaml, with their members and payoffs spelled out.</summary>
    private static IEnumerable<Theme> Mechanics(IReadOnlyList<ProcessedCard> cards, TaggerIndex? tagger, Dictionary<string, int> byOracle, CompiledConfig config, Rules rules)
    {
        foreach (var m in config.Themes.Mechanics)
        {
            var theme = new Theme
            {
                Id = m.Id,
                Kind = "mechanic",
                Name = m.Name,
                Description = m.Description,
                MemberTagName = m.Name,
                PayoffTagName = new LocalizedText { En = $"{m.Name.En} payoff", Pl = $"nagroda: {m.Name.Pl}" },
                MembersLabel = m.MemberLabel.En.Length > 0 ? m.MemberLabel : new LocalizedText { En = "enablers", Pl = "karty bazowe" },
            };
            foreach (var source in m.Members) Collect(source, theme.Members);
            foreach (var source in m.Payoffs) Collect(source, theme.Payoffs);
            yield return theme;
        }

        void Collect(ThemeSourceYaml source, Dictionary<int, (int, TagSource)> into)
        {
            if (source.Tag is { } tag && config.TagIds.TryGetValue(tag, out var tagId))
            {
                for (var i = 0; i < cards.Count; i++)
                    if (cards[i].Tags.Any(h => h.TagId == tagId)) into.TryAdd(i, (rules.Tag, TagSource.Rule));
            }
            if (source.Keyword is { } keyword)
            {
                for (var i = 0; i < cards.Count; i++)
                    if (cards[i].Keywords.Any(k => string.Equals(k, keyword, StringComparison.OrdinalIgnoreCase))) into.TryAdd(i, (rules.Keyword, TagSource.Rule));
            }
            if (source.Type is { } type)
            {
                var word = type.ToLowerInvariant();
                for (var i = 0; i < cards.Count; i++)
                    if (TypeWords(cards[i].TypeLine).Contains(word)) into.TryAdd(i, (rules.CardType, TagSource.Rule));
            }
            if (source.Tagger is { } slug && tagger is not null)
            {
                foreach (var oracle in tagger.Oracles(slug, withChildren: true))
                    if (byOracle.TryGetValue(oracle, out var i)) into.TryAdd(i, (0, TagSource.Tagger));
            }
        }
    }

    /// <summary>
    /// A theme deck: members and payoffs are its engines (the gates), removal and card draw support it, and quotas keep it on theme.
    /// A theme of lands (Gates, Deserts) plays its members through the mana base instead.
    /// </summary>
    private static ArchetypeDefinition Archetype(Theme theme, IReadOnlyList<ProcessedCard> cards, int memberId, int payoffId, int cardDraw, int boardWipe, ThemeSettings settings)
    {
        var members = theme.Members.Keys.Select(i => cards[i]).ToList();
        var landTheme = members.Count(c => (c.Types & CardType.Land) != 0) * 10 >= members.Count * 6;
        var creatureTheme = members.Count(c => (c.Types & CardType.Creature) != 0) * 10 >= members.Count * 6;
        var memberKey = "theme:" + theme.Id;
        var payoffKey = memberKey + ":payoff";
        Selector Member(int minCards = 0, double weight = 2) => new() { Tag = memberKey, TagId = memberId, Weight = weight, MinCards = minCards };
        Selector Payoff(int minCards = 0, double weight = 3) => new() { Tag = payoffKey, TagId = payoffId, Weight = weight, MinCards = minCards };

        var quotas = new List<Quota>();
        if (!landTheme) quotas.Add(new Quota { Match = Member(), Min = theme.Kind == "typal" ? settings.TribeQuota : settings.MemberQuota, Priority = 3 });
        quotas.Add(new Quota { Match = Payoff(), Min = settings.PayoffQuota, Priority = 3 });
        quotas.Add(new Quota { Match = new Selector { Role = "Removal" }, Min = 4, Priority = 2 });
        if (creatureTheme) quotas.Add(new Quota { Match = new Selector { Type = "Creature" }, Min = 14, Priority = 1 });

        return new ArchetypeDefinition
        {
            Id = theme.Id,
            Name = theme.Name,
            Description = theme.Description,
            Colors = new ColorRule { Core = ColorRule.AnyCore, MaxColors = 2 },
            Engines = landTheme ? [Payoff(settings.DeckPayoffs)] : [Member(settings.DeckMembers), Payoff(settings.DeckPayoffs)],
            Payoffs = [],
            Fuel = [],
            Support = [new Selector { Role = "Removal", Weight = 1 }, new Selector { Tag = TagKeys.CardDraw, TagId = cardDraw, Weight = 0.5 }],
            Avoid = creatureTheme ? [new Selector { Tag = TagKeys.BoardWipe, TagId = boardWipe, Weight = -2 }] : [],
            Quotas = quotas.ToArray(),
            Curve = settings.Curve.Select(kv => new CurveTarget { Bucket = kv.Key, Count = kv.Value }).ToArray(),
            Lands = new LandRange { Min = settings.Lands.Min, Max = settings.Lands.Max, MaxTapped = settings.Lands.MaxTapped },
            Weights = new AssemblyWeights(),
            LandPreference = landTheme ? Member() : null,
            LandGate = landTheme ? Member() : null,
            LandGateMinCopies = landTheme ? 8 : 0,
            Theme = new ThemeInfo
            {
                Kind = theme.Kind,
                MemberTag = memberKey,
                PayoffTag = payoffKey,
                Members = theme.MembersLabel,
                Payoffs = new LocalizedText { En = "payoffs", Pl = "nagrody" },
            },
        };
    }

    /// <summary>Rules text of every face with the card's own names replaced by "~", so a Goblin named "Goblin Guide" does not name Goblins.</summary>
    private static string TextOf(ProcessedCard card)
    {
        var text = string.Join('\n', card.Faces.Select(f => f.OracleText));
        foreach (var name in card.Faces.Select(f => f.Name).Append(card.Name).Where(n => n.Length > 2).OrderByDescending(n => n.Length))
            text = text.Replace(name, "~", StringComparison.Ordinal);
        return text;
    }

    private static string MainTypes(string typeLine)
    {
        var dash = typeLine.IndexOf('—');
        return dash < 0 ? typeLine : typeLine[..dash];
    }

    private static bool IsCreature(string typeLine) => MainTypes(typeLine).Contains("Creature", StringComparison.Ordinal);

    private static bool IsKindred(string typeLine)
        => MainTypes(typeLine).Contains("Kindred", StringComparison.Ordinal) || MainTypes(typeLine).Contains("Tribal", StringComparison.Ordinal);

    /// <summary>Lower-case words of a type line: types, supertypes and subtypes of every face.</summary>
    private static IEnumerable<string> TypeWords(string typeLine)
        => typeLine.Split([' ', '—', '/'], StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant());

    public static string Plural(string type)
    {
        if (IrregularPlurals.TryGetValue(type, out var p)) return p;
        if (type.EndsWith('s') || type.EndsWith('x') || type.EndsWith('z') || type.EndsWith("ch", StringComparison.Ordinal) || type.EndsWith("sh", StringComparison.Ordinal)) return type + "es";
        if (type.Length > 1 && type.EndsWith('y') && !"aeiou".Contains(type[^2])) return type[..^1] + "ies";
        return type + "s";
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
