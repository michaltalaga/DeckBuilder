using DeckBuilder.Core.Matching;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Tests;

public class ManaCostTests
{
    [Theory]
    [InlineData("{2}{W}{W}", 4, 2, false)]
    [InlineData("{X}{R}", 1, 0, true)]
    [InlineData("{W/U}{W/U}", 2, 0, false)]
    [InlineData("{2/W}", 2, 0, false)]
    [InlineData("{B/P}", 1, 0, false)]
    [InlineData("", 0, 0, false)]
    [InlineData("{1}{R} // {1}{U}", 2, 1, false)]
    public void ParsesManaValueGenericAndX(string text, int mv, int generic, bool hasX)
    {
        var cost = ManaCost.Parse(text);
        Assert.Equal(mv, cost.ManaValue);
        Assert.Equal(generic, cost.Generic);
        Assert.Equal(hasX, cost.HasX);
    }

    [Fact]
    public void WeightsHybridPipsByHalf()
    {
        var cost = ManaCost.Parse("{W}{W/U}{B/P}");
        Assert.Equal(1.5, cost.PipWeight(Color.W));
        Assert.Equal(0.5, cost.PipWeight(Color.U));
        Assert.Equal(1.0, cost.PipWeight(Color.B));
        Assert.Equal(1, cost.MonoPipCount(Color.W));
        Assert.Equal(0, cost.MonoPipCount(Color.U));
        Assert.Equal(Color.W | Color.U | Color.B, cost.Colors);
    }

    [Fact]
    public void CountsDoublePips()
    {
        Assert.Equal(2, ManaCost.Parse("{1}{B}{B}").MonoPipCount(Color.B));
    }
}

public class TypeLineTests
{
    [Fact]
    public void ParsesTypesAndSubtypes()
    {
        var types = TypeLineParser.ParseTypes("Legendary Artifact Creature — Golem Construct");
        Assert.Equal(CardType.Legendary | CardType.Artifact | CardType.Creature, types);
        Assert.Equal(new[] { "Golem", "Construct" }, TypeLineParser.ParseSubtypes("Legendary Artifact Creature — Golem Construct"));
    }

    [Fact]
    public void UsesTheFrontFaceForTypesButUnionsSubtypes()
    {
        var line = "Creature — Human Knight // Sorcery — Adventure";
        Assert.Equal(CardType.Creature, TypeLineParser.ParseTypes(line));
        Assert.Equal(new[] { "Human", "Knight", "Adventure" }, TypeLineParser.ParseSubtypes(line));
    }

    [Fact]
    public void BasicLandsAreBasic()
    {
        Assert.Equal(CardType.Basic | CardType.Land, TypeLineParser.ParseTypes("Basic Land — Swamp"));
    }
}

public class NameKeyTests
{
    [Theory]
    [InlineData("Lightning Bolt", "lightning bolt")]
    [InlineData("  Jötun Grunt ", "jotun grunt")]
    [InlineData("Æther Vial", "aether vial")]
    [InlineData("Fire // Ice", "fire ice")]
    [InlineData("Ajani's Pridemate", "ajani s pridemate")]
    [InlineData("Ajani’s Pridemate", "ajani s pridemate")]
    [InlineData("Lim-Dûl the Necromancer", "lim dul the necromancer")]
    public void NormalizesNames(string input, string expected)
    {
        Assert.Equal(expected, NameKey.Normalize(input));
    }

    [Fact]
    public void FrontFaceStopsAtTheSlashes()
    {
        Assert.Equal("fire", NameKey.FrontFace("Fire // Ice"));
    }
}

public class FormatsTests
{
    [Fact]
    public void ArenaFormatsParseAndKeepTheirOwnLegalityBits()
    {
        Assert.True(Formats.TryParse("Historic", out var historic));
        Assert.Equal(Format.Historic, historic);
        Assert.False(Formats.TryParse("explorer", out _)); // retired: Scryfall no longer lists it
        Assert.True(Formats.TryParse("timeless", out _));
        // Two bits per format: legal and restricted, none shared.
        var bits = Formats.All.SelectMany(f => new[] { Formats.LegalBit(f), Formats.RestrictedBit(f) }).ToArray();
        Assert.Equal(bits.Length, bits.Distinct().Count());
        Assert.Equal(Formats.All.Length, Formats.Keys.Length);
    }
}

public class ColorsTests
{
    [Fact]
    public void CodeIsWubrgOrdered()
    {
        Assert.Equal("WB", Colors.ToCode(Color.B | Color.W));
        Assert.Equal("C", Colors.ToCode(Color.None));
        Assert.Equal(Color.R | Color.G, Colors.Parse("gr"));
        Assert.True(Colors.IsSubsetOf(Color.B, Color.B | Color.W));
        Assert.False(Colors.IsSubsetOf(Color.R, Color.B | Color.W));
    }
}

public class LevenshteinTests
{
    [Theory]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("abc", "acb", 1)]
    [InlineData("same", "same", 0)]
    public void ComputesDistance(string a, string b, int expected)
    {
        Assert.Equal(expected, Levenshtein.Distance(a, b, 5));
    }

    [Fact]
    public void StopsEarlyAboveTheBound()
    {
        Assert.Equal(3, Levenshtein.Distance("lightning bolt", "counterspell", 2));
    }
}
