using DeckBuilder.Core.Index;
using DeckBuilder.DataBuild.Build;
using DeckBuilder.DataBuild.Scryfall;

namespace DeckBuilder.DataBuild.Tests;

public class IndexBinaryTests
{
    private static async Task<IndexDocument> FixtureDocumentAsync()
    {
        var processor = new CardProcessor();
        await foreach (var card in JsonlReader.ReadAsync(Path.Combine(TestPaths.FixturesDir, "mini-default-cards.jsonl"), ScryfallJsonContext.Default.ScryfallCard))
            processor.Add(card);
        var cards = processor.Finish();
        var doc = IndexWriter.ToDocument(cards);
        doc.Version = "abc123";
        return doc;
    }

    [Fact]
    public async Task RoundTripsEveryColumn()
    {
        var doc = await FixtureDocumentAsync();
        var bytes = IndexBinary.Write(doc);
        var back = IndexBinary.Read(bytes);

        Assert.Equal(doc.Schema, back.Schema);
        Assert.Equal(doc.Version, back.Version);
        Assert.Equal(doc.Count, back.Count);
        Assert.Equal(doc.Name, back.Name);
        Assert.Equal(doc.ManaCost, back.ManaCost);
        Assert.Equal(doc.Cmc, back.Cmc);
        Assert.Equal(doc.Mv, back.Mv);
        Assert.Equal(doc.Types, back.Types);
        Assert.Equal(doc.TypeLine, back.TypeLine);
        Assert.Equal(doc.Colors, back.Colors);
        Assert.Equal(doc.Identity, back.Identity);
        Assert.Equal(doc.Produced, back.Produced);
        Assert.Equal(doc.Legal, back.Legal);
        Assert.Equal(doc.Rarity, back.Rarity);
        Assert.Equal(doc.Power, back.Power);
        Assert.Equal(doc.Toughness, back.Toughness);
        Assert.Equal(doc.Rank, back.Rank);
        Assert.Equal(doc.Set, back.Set);
        Assert.Equal(doc.Number, back.Number);
        Assert.Equal(doc.Layout, back.Layout);
        Assert.Equal(doc.FaceOff, back.FaceOff);
        Assert.Equal(doc.FaceName, back.FaceName);
        Assert.Equal(doc.FaceCost, back.FaceCost);
        Assert.Equal(doc.FaceType, back.FaceType);
        Assert.Equal(doc.TagOff, back.TagOff);
        Assert.Equal(doc.TagVal, back.TagVal);
    }

    [Fact]
    public void NegativeAndLargeNumbersSurviveTheVarintEncoding()
    {
        var doc = new IndexDocument
        {
            Count = 3,
            Name = ["a", "b", "c"],
            ManaCost = ["", "{X}", ""],
            Cmc = [0, 1, 7],
            Mv = [0, 1, 7],
            Types = [1, 2, 1 << 13],
            TypeLine = ["Creature", "Land", "Creature"],
            Colors = [0, 31, 4],
            Identity = [0, 31, 4],
            Produced = [0, 31, 0],
            Legal = [0, 1 << 13, 5],
            Rarity = [0, 1, 3],
            Power = [-2, -1, 15],
            Toughness = [-2, -1, 15],
            Rank = [0, 30000, 123456],
            Set = ["m10", "m10", "2x2"],
            Number = ["1", "2", "3★"],
            Layout = [0, 1, 99],
            FaceOff = [0, 0, 2, 2],
            FaceName = ["Fire", "Ice"],
            FaceCost = ["{1}{R}", "{1}{U}"],
            FaceType = ["Instant", "Instant"],
            TagOff = [0, 1, 1, 3],
            TagVal = [IndexDocument.EncodeTag(5, 3, 1), IndexDocument.EncodeTag(27, 1023, 3), IndexDocument.EncodeTag(0, 0, 2)],
        };
        var back = IndexBinary.Read(IndexBinary.Write(doc));
        Assert.Equal(doc.Power, back.Power);
        Assert.Equal(doc.Toughness, back.Toughness);
        Assert.Equal(doc.Rank, back.Rank);
        Assert.Equal(doc.Legal, back.Legal);
        Assert.Equal(doc.TagVal, back.TagVal);
        Assert.Equal(doc.Number, back.Number);
        Assert.Equal(doc.FaceOff, back.FaceOff);
    }

    [Fact]
    public async Task GzipRoundTripIsSmallerThanJson()
    {
        var doc = await FixtureDocumentAsync();
        var gz = IndexBinary.WriteGzip(doc);
        var back = IndexBinary.ReadGzip(new MemoryStream(gz));
        Assert.Equal(doc.Name, back.Name);
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(doc, IndexJsonContext.Default.IndexDocument);
        Assert.True(gz.Length < json.Length, $"gz {gz.Length} vs json {json.Length}");
    }

    [Fact]
    public void RejectsForeignFiles()
    {
        Assert.Throws<InvalidDataException>(() => IndexBinary.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
    }
}
