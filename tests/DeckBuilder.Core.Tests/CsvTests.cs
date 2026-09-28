using DeckBuilder.Core.Csv;

namespace DeckBuilder.Core.Tests;

public class CsvParserTests
{
    [Fact]
    public void ParsesQuotesEscapesAndBom()
    {
        var text = "﻿Name,Quantity\r\n\"Ajani, Caller of the \"\"Pride\"\"\",2\r\n\"Multi\nLine\",1\r\n";
        var table = CsvParser.Parse(text);
        Assert.Equal(new[] { "Name", "Quantity" }, table.Header);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("Ajani, Caller of the \"Pride\"", table.Rows[0][0]);
        Assert.Equal("Multi\nLine", table.Rows[1][0]);
    }

    [Fact]
    public void DetectsSemicolonDelimiter()
    {
        var table = CsvParser.Parse("Name;Quantity\nLightning Bolt;4\n");
        Assert.Equal(';', table.Delimiter);
        Assert.Equal("4", table.Rows[0][1]);
    }

    [Fact]
    public void SkipsBlankLines()
    {
        var table = CsvParser.Parse("Name,Quantity\n\nLightning Bolt,4\n\n");
        Assert.Single(table.Rows);
    }
}

public class ProviderTests
{
    private const string ArchidektFull = "Quantity,Name,Finish,Condition,Date Added,Language,Purchase Price,Tags,Edition Name,Edition Code,Multiverse Id,Scryfall ID,Collector Number\n" +
                                         "2,Lightning Bolt,Foil,NM,2024-01-01,EN,,,Magic 2010,m10,191089,b0c2e8f0-8e0e-4b2f-9d2c-000000000001,146\n";

    [Fact]
    public void DetectsArchidektWithFullHeader()
    {
        var parsed = ProviderDetector.Parse(ArchidektFull);
        Assert.Equal("archidekt", parsed.ProviderId);
        var row = Assert.Single(parsed.Rows);
        Assert.Equal("Lightning Bolt", row.Name);
        Assert.Equal(2, row.Quantity);
        Assert.Equal("m10", row.SetCode);
        Assert.Equal("146", row.CollectorNumber);
        Assert.Equal("b0c2e8f0-8e0e-4b2f-9d2c-000000000001", row.ScryfallId);
        Assert.Equal(Finish.Foil, row.Finish);
    }

    [Fact]
    public void DetectsArchidektWithMinimalHeader()
    {
        var parsed = ProviderDetector.Parse("Quantity,Name,Finish\n1,Doom Blade,Normal\n");
        Assert.Equal("archidekt", parsed.ProviderId);
        Assert.Null(parsed.Rows[0].SetCode);
        Assert.Equal(Finish.Normal, parsed.Rows[0].Finish);
    }

    [Fact]
    public void DetectsMoxfield()
    {
        var text = "Count,Tradelist Count,Name,Edition,Condition,Language,Foil,Tags,Last Modified,Collector Number,Alter,Proxy,Purchase Price\n" +
                   "3,0,Viscera Seer,m11,Near Mint,English,foil,,,118,,,\n";
        var parsed = ProviderDetector.Parse(text);
        Assert.Equal("moxfield", parsed.ProviderId);
        var row = parsed.Rows[0];
        Assert.Equal(3, row.Quantity);
        Assert.Equal("m11", row.SetCode);
        Assert.Equal("118", row.CollectorNumber);
        Assert.Equal(Finish.Foil, row.Finish);
    }

    [Fact]
    public void DetectsManaBox()
    {
        var text = "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Condition,Language,Purchase price currency\n" +
                   "Llanowar Elves,m19,Core Set 2019,314,normal,common,4,1234,aaaa-bbbb,0.2,false,false,near_mint,en,USD\n";
        var parsed = ProviderDetector.Parse(text);
        Assert.Equal("manabox", parsed.ProviderId);
        Assert.Equal(4, parsed.Rows[0].Quantity);
        Assert.Equal("m19", parsed.Rows[0].SetCode);
        Assert.Equal("aaaa-bbbb", parsed.Rows[0].ScryfallId);
    }

    [Fact]
    public void FallsBackToSimpleCsv()
    {
        var parsed = ProviderDetector.Parse("Card,Qty\nCounterspell,4\n");
        Assert.Equal("simple", parsed.ProviderId);
        Assert.Equal(4, parsed.Rows[0].Quantity);
    }

    [Fact]
    public void ParsesTextLists()
    {
        var parsed = ProviderDetector.Parse("Deck\n4 Lightning Bolt (M10) 146\n2x Counterspell\nViscera Seer\n\nSideboard\n1 Doom Blade\n");
        Assert.Equal("text", parsed.ProviderId);
        Assert.Equal(4, parsed.Rows.Count);
        Assert.Equal(("Lightning Bolt", 4, "m10", "146"), (parsed.Rows[0].Name, parsed.Rows[0].Quantity, parsed.Rows[0].SetCode, parsed.Rows[0].CollectorNumber));
        Assert.Equal(("Counterspell", 2), (parsed.Rows[1].Name, parsed.Rows[1].Quantity));
        Assert.Equal(("Viscera Seer", 1), (parsed.Rows[2].Name, parsed.Rows[2].Quantity));
    }

    [Fact]
    public void ReadsADeckListSectionBySection()
    {
        const string arena = "About\nName Dimir Zombies\n\nDeck\n4 Opt (FDN) 512\n1 Kiora, the Rising Tide (FDN) 45\n4 A-Brazen Borrower (ELD) 39\n7 Island (FDN) 275\n\nSideboard\n2 Essence Scatter (FDN) 153\n";
        var deck = TextListParser.ReadDeck(arena);

        Assert.Equal("Dimir Zombies", deck.Name);
        Assert.Equal(("Opt", 4, "fdn", "512"), (deck.Deck[0].Name, deck.Deck[0].Quantity, deck.Deck[0].SetCode, deck.Deck[0].CollectorNumber));
        // A comma in a name is part of it; "A-" marks MTG Arena's own rebalanced card, which is the paper card here.
        Assert.Equal(["Opt", "Kiora, the Rising Tide", "Brazen Borrower", "Island"], deck.Deck.Select(r => r.Name));
        Assert.Equal([("Essence Scatter", 2)], deck.Sideboard.Select(r => (r.Name, r.Quantity)));

        // As a collection the same paste owns every card, sideboard included, and the "About" block is not a card.
        var parsed = ProviderDetector.Parse(arena);
        Assert.Equal("text", parsed.ProviderId);
        Assert.Equal(5, parsed.Rows.Count);
        Assert.DoesNotContain(parsed.Rows, r => r.Name.StartsWith("Name", StringComparison.Ordinal));
    }

    [Fact]
    public void ReportsUnknownFormats()
    {
        var parsed = ProviderDetector.Parse("foo,bar\n1,2\n");
        Assert.Equal("unknown-format", parsed.Error);
    }

    [Fact]
    public void QuantityDefaultsToOneWhenTheColumnIsMissing()
    {
        var parsed = ProviderDetector.Parse("Name,Edition Code\nDoom Blade,m12\n");
        Assert.Equal(1, parsed.Rows[0].Quantity);
    }
}
