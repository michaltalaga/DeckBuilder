using DeckBuilder.Core.Model;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Config;
using DeckBuilder.DataBuild.Tagging;

namespace DeckBuilder.DataBuild.Tests;

public class ConfigTests
{
    [Fact]
    public void LoadsTheRealConfig()
    {
        var config = ConfigLoader.Load(TestPaths.ConfigDir);
        Assert.True(config.Tags.Length >= 25);
        Assert.True(config.Rules.Length >= 30);
        Assert.Equal(13, config.Archetypes.Length);
        Assert.Equal(0.35, config.Settings.Feasibility.EngineWeight);
        // The generic strategies are built in every color and pair.
        Assert.All(config.Archetypes.Where(a => a.Id is "midrange" or "control" or "aggro" or "tokens" or "counters" or "spells"),
            a => Assert.True(a.Colors.IsAnyCore, a.Id));
        Assert.False(config.Archetypes.Single(a => a.Id == "ramp").Colors.IsAnyCore);
        Assert.All(config.Archetypes, a => Assert.NotEmpty(a.Engines));
        Assert.All(config.Archetypes.SelectMany(a => a.Engines.Concat(a.Payoffs).Concat(a.Fuel).Concat(a.Support).Concat(a.Avoid)),
            s => Assert.True(s.Tag is null || s.TagId >= 0, s.Label));
        Assert.Contains(config.Archetypes, a => a.Id == "gates" && a.LandGate is not null && a.LandGateMinCopies == 8);
        Assert.Contains(config.Archetypes.SelectMany(a => a.Quotas), q => q.Match.Group == "fuel");
    }

    [Fact]
    public void RejectsUnknownTags()
    {
        var ex = Assert.Throws<ConfigException>(() => LoadArchetype("id: bad\nname: { en: Bad }\ncolors: { core: B }\nrequirements:\n  engines: [ { tag: no-such-tag } ]\n"));
        Assert.Contains("no-such-tag", ex.Message);
    }

    [Fact]
    public void AcceptsAnyAsCoreColorButNotSeveralColors()
    {
        var archetype = LoadArchetype("id: good\nname: { en: Good }\ncolors: { core: Any, secondary: [W], maxColors: 2 }\nrequirements:\n  engines: [ { role: Removal } ]\n");
        Assert.True(archetype.Colors.IsAnyCore);
        Assert.Equal(Color.None, archetype.Colors.CoreColor);
        Assert.Empty(archetype.Colors.Secondary);

        var ex = Assert.Throws<ConfigException>(() => LoadArchetype("id: bad\nname: { en: Bad }\ncolors: { core: WU }\nrequirements:\n  engines: [ { role: Removal } ]\n"));
        Assert.Contains("colors.core", ex.Message);
    }

    /// <summary>Compiles one archetype file next to the real tags.</summary>
    private static Core.Archetypes.ArchetypeDefinition LoadArchetype(string yaml)
    {
        var dir = Path.Combine(Path.GetTempPath(), "deckbuilder-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "archetypes"));
        File.Copy(Path.Combine(TestPaths.ConfigDir, "tags.yaml"), Path.Combine(dir, "tags.yaml"));
        File.WriteAllText(Path.Combine(dir, "archetypes", "archetype.yaml"), yaml);
        try
        {
            return Assert.Single(ConfigLoader.Load(dir).Archetypes);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class TaggingTests
{
    private static readonly Lazy<CompiledConfig> Config = new(() => ConfigLoader.Load(TestPaths.ConfigDir));

    private static HashSet<string> TagsOf(string name, string cost, string typeLine, string oracle, string[]? keywords = null, int power = -1, string? produced = null)
    {
        var mc = ManaCost.Parse(cost);
        var card = new ProcessedCard
        {
            OracleId = "x",
            Name = name,
            PrimaryManaCost = cost,
            Cmc = mc.ManaValue,
            EffectiveMv = mc.ManaValue,
            Types = TypeLineParser.ParseTypes(typeLine) | ((keywords ?? []).Contains("Changeling") ? CardType.Changeling : CardType.None),
            TypeLine = typeLine,
            Colors = mc.Colors,
            Identity = mc.Colors,
            Produced = Colors.Parse(produced),
            LegalityMask = 0,
            Rarity = Rarity.Common,
            Power = power,
            Toughness = -1,
            EdhrecRank = 0,
            Layout = Layout.Normal,
            Faces = [new FaceData { Name = name, ManaCost = cost, TypeLine = typeLine, OracleText = oracle, Power = power, Toughness = -1, Colors = mc.Colors }],
            Keywords = keywords ?? [],
            CanonicalPrintingId = "",
            Set = "tst",
            CollectorNumber = "1",
            ImageSmall = null,
        };
        var tagger = new RuleTagger(Config.Value.CompiledRules);
        return tagger.Evaluate(card.ToTaggable()).Select(r => Config.Value.Tags[r.TagId].Key).ToHashSet();
    }

    [Theory]
    [InlineData("Doom Blade", "{1}{B}", "Instant", "Destroy target nonblack creature.", "removal-creature", "board-wipe")]
    [InlineData("Swords to Plowshares", "{W}", "Instant", "Exile target creature. Its controller gains life equal to its power.", "removal-creature", "lifegain")]
    [InlineData("Wrath of God", "{2}{W}{W}", "Sorcery", "Destroy all creatures. They can't be regenerated.", "board-wipe", "removal-creature")]
    [InlineData("Fling-ish", "{1}{R}", "Instant", "Destroy target creature you control. It deals damage equal to its power to any target.", "burn", "removal-creature")]
    [InlineData("Lightning Bolt", "{R}", "Instant", "Lightning Bolt deals 3 damage to any target.", "burn", "counterspell")]
    [InlineData("Counterspell", "{U}{U}", "Instant", "Counter target spell.", "counterspell", "bounce")]
    [InlineData("Unsummon", "{U}", "Instant", "Return target creature to its owner's hand.", "bounce", "removal-creature")]
    [InlineData("Divination", "{2}{U}", "Sorcery", "Draw two cards.", "card-draw", "ramp")]
    [InlineData("Rampant Growth", "{1}{G}", "Sorcery", "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "ramp", "card-draw")]
    [InlineData("Llanowar Elves", "{G}", "Creature — Elf Druid", "{T}: Add {G}.", "mana-dork", "elf-payoff")]
    [InlineData("Elvish Archdruid", "{1}{G}{G}", "Creature — Elf Druid", "Other Elf creatures you control get +1/+1.\n{T}: Add {G} for each Elf you control.", "elf-payoff", "removal-creature")]
    [InlineData("Ajani's Pridemate", "{1}{W}", "Creature — Cat Soldier", "Whenever you gain life, put a +1/+1 counter on Ajani's Pridemate.", "lifegain-trigger", "lifegain")]
    [InlineData("Soul Warden", "{W}", "Creature — Human Cleric", "Whenever another creature enters, you gain 1 life.", "lifegain", "lifegain-trigger")]
    [InlineData("Viscera Seer", "{B}", "Creature — Vampire Wizard", "Sacrifice a creature: Scry 1.", "sac-outlet", "dies-trigger")]
    [InlineData("Blood Artist", "{1}{B}", "Creature — Vampire", "Whenever Blood Artist or another creature dies, target player loses 1 life and you gain 1 life.", "dies-trigger", "sac-outlet")]
    [InlineData("Doomed Dissenter", "{1}{B}", "Creature — Human", "When Doomed Dissenter dies, create a 2/2 black Zombie creature token.", "self-dies-value", "dies-trigger")]
    [InlineData("Gray Merchant", "{3}{B}{B}", "Creature — Zombie", "When Gray Merchant enters, each opponent loses X life, where X is your devotion to black.", "drain", "burn")]
    [InlineData("Overrun", "{2}{G}{G}{G}", "Sorcery", "Creatures you control get +3/+3 and gain trample until end of turn.", "mass-pump", "counters-plus1")]
    [InlineData("Giant Growth", "{G}", "Instant", "Target creature gets +3/+3 until end of turn.", "", "mass-pump")]
    [InlineData("Dragon Tempest", "{1}{R}", "Enchantment", "Creatures with flying you control have haste.\nWhenever a Dragon enters under your control, it deals X damage to any target.", "dragon-payoff", "evasive")]
    [InlineData("Guild Summit", "{2}{U}", "Enchantment", "When Guild Summit enters, you may tap any number of untapped Gates you control. Draw a card for each Gate tapped this way.", "gate-payoff", "ramp")]
    [InlineData("Young Pyromancer", "{1}{R}", "Creature — Human Shaman", "Whenever you cast an instant or sorcery spell, create a 1/1 red Elemental creature token.", "spell-cast-trigger", "removal-creature")]
    public void RulesTagTheExpectedCards(string name, string cost, string type, string oracle, string expected, string notExpected)
    {
        var tags = TagsOf(name, cost, type, oracle);
        if (expected.Length > 0) Assert.Contains(expected, tags);
        Assert.DoesNotContain(notExpected, tags);
    }

    [Fact]
    public void KeywordsDriveEvasionLifelinkAndHaste()
    {
        var tags = TagsOf("Vampire Nighthawk", "{1}{B}{B}", "Creature — Vampire Shaman", "Flying\nDeathtouch\nLifelink", ["Flying", "Deathtouch", "Lifelink"], power: 2);
        Assert.Contains("evasive", tags);
        Assert.Contains("lifegain", tags);
        var haste = TagsOf("Goblin Guide", "{R}", "Creature — Goblin Scout", "Haste", ["Haste"], power: 2);
        Assert.Contains("haste-or-flash", haste);
    }

    [Fact]
    public void LandsGetLandTags()
    {
        var gate = TagsOf("Gateway Plaza", "", "Land — Gate", "Gateway Plaza enters tapped.\n{T}: Add one mana of any color.", produced: "WUBRG");
        Assert.Contains("gate-land", gate);
        Assert.Contains("enters-tapped", gate);
        Assert.Contains("dual-land", gate);
        Assert.DoesNotContain("ramp", gate);
        var basic = TagsOf("Swamp", "", "Basic Land — Swamp", "({T}: Add {B}.)", produced: "B");
        Assert.DoesNotContain("dual-land", basic);
    }

    [Fact]
    public void ModernTemplatingWithThisCreatureIsHandled()
    {
        var artist = TagsOf("Blood Artist", "{1}{B}", "Creature — Vampire", "Whenever this creature or another creature dies, target player loses 1 life and you gain 1 life.");
        Assert.Contains("dies-trigger", artist);
        var dissenter = TagsOf("Doomed Dissenter", "{1}{B}", "Creature — Human", "When this creature dies, create a 2/2 black Zombie creature token.");
        Assert.Contains("self-dies-value", dissenter);
        var tapland = TagsOf("Scoured Barrens", "", "Land", "This land enters tapped.\nWhen this land enters, you gain 1 life.\n{T}: Add {W} or {B}.", produced: "WB");
        Assert.Contains("enters-tapped", tapland);
        Assert.Contains("dual-land", tapland);
        var seer = TagsOf("Viscera Seer", "{B}", "Creature — Vampire Wizard", "Sacrifice a creature: Scry 1.");
        Assert.Contains("sac-outlet", seer);
        var selfSac = TagsOf("Sakura-Tribe Elder", "{1}{G}", "Creature — Snake Shaman", "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.");
        Assert.DoesNotContain("sac-outlet", selfSac);
        Assert.Contains("ramp", selfSac);
    }

    [Fact]
    public void ProcessorReplacesTheCardNameAndStripsReminderText()
    {
        var text = OracleTextProcessor.Process("Krenko, Mob Boss can't block. (Reminder.)\n{T}: Create X tokens where X is the number of Goblins you control. Krenko taps.", "Krenko, Mob Boss", "Krenko, Mob Boss");
        Assert.Equal("~ can't block.\n{t}: create x tokens where x is the number of goblins you control. ~ taps.", text);
    }
}
