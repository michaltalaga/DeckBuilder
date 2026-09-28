using System.Security.Cryptography;
using System.Text.Json;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.DataBuild.Build;

/// <summary>Serializes processed cards into the versioned static index folder and writes the manifest.</summary>
public static class IndexWriter
{
    /// <summary>The card columns; rating columns (one fit column per <paramref name="fitKeys"/> entry) only when some card is rated.</summary>
    public static IndexDocument ToDocument(IReadOnlyList<ProcessedCard> cards, IReadOnlyList<string>? fitKeys = null)
    {
        var n = cards.Count;
        var doc = new IndexDocument
        {
            Count = n,
            Name = new string[n],
            ManaCost = new string[n],
            Cmc = new int[n],
            Mv = new int[n],
            Types = new int[n],
            TypeLine = new string[n],
            Colors = new int[n],
            Identity = new int[n],
            Produced = new int[n],
            Legal = new int[n],
            Rarity = new int[n],
            Power = new int[n],
            Toughness = new int[n],
            Rank = new int[n],
            Set = new string[n],
            Number = new string[n],
            Layout = new int[n],
            FaceOff = new int[n + 1],
            TagOff = new int[n + 1],
        };
        var faceName = new List<string>();
        var faceCost = new List<string>();
        var faceType = new List<string>();
        var tagVal = new List<int>();
        for (var i = 0; i < n; i++)
        {
            var c = cards[i];
            doc.Name[i] = c.Name;
            doc.ManaCost[i] = c.PrimaryManaCost;
            doc.Cmc[i] = c.Cmc;
            doc.Mv[i] = c.EffectiveMv;
            doc.Types[i] = (int)c.Types;
            doc.TypeLine[i] = c.TypeLine;
            doc.Colors[i] = (int)c.Colors;
            doc.Identity[i] = (int)c.Identity;
            doc.Produced[i] = (int)c.Produced;
            doc.Legal[i] = c.LegalityMask;
            doc.Rarity[i] = (int)c.Rarity;
            doc.Power[i] = c.Power;
            doc.Toughness[i] = c.Toughness;
            doc.Rank[i] = c.EdhrecRank;
            doc.Set[i] = c.Set;
            doc.Number[i] = c.CollectorNumber;
            doc.Layout[i] = (int)c.Layout;
            doc.FaceOff[i] = faceName.Count;
            if (c.Faces.Length > 1)
            {
                foreach (var f in c.Faces)
                {
                    faceName.Add(f.Name);
                    faceCost.Add(f.ManaCost);
                    faceType.Add(f.TypeLine);
                }
            }
            doc.TagOff[i] = tagVal.Count;
            foreach (var t in c.Tags.OrderBy(t => t.TagId))
                tagVal.Add(IndexDocument.EncodeTag(t.TagId, t.RuleId, (int)t.Sources));
        }
        doc.FaceOff[n] = faceName.Count;
        doc.TagOff[n] = tagVal.Count;
        doc.FaceName = faceName.ToArray();
        doc.FaceCost = faceCost.ToArray();
        doc.FaceType = faceType.ToArray();
        doc.TagVal = tagVal.ToArray();

        if (cards.Any(c => c.ArenaRarity >= 0))
        {
            doc.ArenaRarity = new int[n];
            for (var i = 0; i < n; i++) doc.ArenaRarity[i] = cards[i].ArenaRarity;
        }

        if (cards.Any(c => c.Rating >= 0))
        {
            fitKeys ??= [];
            var stride = fitKeys.Count;
            doc.Rating = new int[n];
            doc.FitKeys = fitKeys.ToArray();
            doc.Fit = new int[n * stride];
            for (var i = 0; i < n; i++)
            {
                var c = cards[i];
                doc.Rating[i] = c.Rating;
                for (var a = 0; a < stride; a++)
                    doc.Fit[i * stride + a] = c.Rating >= 0 && c.Fit is { } fit && fit.TryGetValue(fitKeys[a], out var v) ? v : -1;
            }
        }
        return doc;
    }

    public static Dictionary<string, Dictionary<string, PrintingEntry>> BuildShards(IReadOnlyList<ProcessedCard> cards, IReadOnlyList<PrintingRecord> printings)
    {
        var indexByOracle = new Dictionary<string, int>(cards.Count, StringComparer.Ordinal);
        for (var i = 0; i < cards.Count; i++) indexByOracle[cards[i].OracleId] = i;
        var shards = new Dictionary<string, Dictionary<string, PrintingEntry>>(StringComparer.Ordinal);
        foreach (var p in printings)
        {
            if (!indexByOracle.TryGetValue(p.OracleId, out var cardIndex)) continue;
            if (!shards.TryGetValue(p.Set, out var shard)) shards[p.Set] = shard = new Dictionary<string, PrintingEntry>(StringComparer.Ordinal);
            if (!shard.ContainsKey(p.CollectorNumber)) shard[p.CollectorNumber] = new PrintingEntry { C = cardIndex, P = p.PrintingId };
        }
        return shards;
    }

    public static byte[] PrintingIdBlob(IReadOnlyList<ProcessedCard> cards)
    {
        var blob = new byte[cards.Count * 16];
        for (var i = 0; i < cards.Count; i++)
        {
            if (!Guid.TryParse(cards[i].CanonicalPrintingId, out var guid)) continue;
            guid.TryWriteBytes(blob.AsSpan(i * 16, 16));
        }
        return blob;
    }

    /// <summary>
    /// Arena card id → card index for every Arena printing of an indexed card. Alchemy rebalances ("A-Name") are
    /// digital-only and not indexed; owning one on Arena implies owning the card of the same name, so they map to it.
    /// </summary>
    public static ArenaIdMap BuildArenaIds(IReadOnlyList<ProcessedCard> cards, IReadOnlyList<ArenaPrinting> printings, out int viaRebalancedName)
    {
        var indexByOracle = new Dictionary<string, int>(cards.Count, StringComparer.Ordinal);
        var indexByName = new Dictionary<string, int>(cards.Count, StringComparer.Ordinal);
        for (var i = 0; i < cards.Count; i++)
        {
            indexByOracle[cards[i].OracleId] = i;
            indexByName.TryAdd(cards[i].Name, i);
        }
        var pairs = new List<(int ArenaId, int CardId)>(printings.Count);
        viaRebalancedName = 0;
        foreach (var p in printings)
        {
            if (indexByOracle.TryGetValue(p.OracleId, out var byOracle))
            {
                pairs.Add((p.ArenaId, byOracle));
                continue;
            }
            if (!p.Name.StartsWith("A-", StringComparison.Ordinal)) continue;
            var baseName = p.Name[2..].Replace(" // A-", " // ", StringComparison.Ordinal);
            if (indexByName.TryGetValue(baseName, out var byName) || indexByName.TryGetValue(p.Name[2..], out byName))
            {
                pairs.Add((p.ArenaId, byName));
                viaRebalancedName++;
            }
        }
        return ArenaIdMap.FromPairs(pairs);
    }

    /// <summary>The rules text of each card (see <see cref="CardTexts"/>).</summary>
    public static CardTexts Texts(IReadOnlyList<ProcessedCard> cards)
        => new(cards.Select(TextOf).ToArray());

    public static string TextOf(ProcessedCard card)
    {
        if (card.Faces.Length == 1) return card.Faces[0].OracleText;
        return string.Join("\n// ", card.Faces.Select(f =>
        {
            var stats = f.Power == -2 || f.Toughness == -2 ? " */*" : f.Power >= 0 ? $" {f.Power}/{f.Toughness}" : "";
            var cost = f.ManaCost.Length > 0 ? " " + f.ManaCost : "";
            return $"{f.Name}{cost} ({f.TypeLine}){stats}: {f.OracleText}";
        }));
    }

    public sealed record WrittenIndex(string Version, string VersionDir, IndexManifest Manifest);

    /// <summary>Writes cards.bin.gz, meta.json, printing-ids.bin, arena-ids.bin, texts.json.gz and shards under a content-hashed version folder, then manifest.json.</summary>
    public static async Task<WrittenIndex> WriteAsync(string outDir, IReadOnlyList<ProcessedCard> cards, IReadOnlyList<PrintingRecord> printings, ArenaIdMap arenaIds, IndexMeta meta, bool keepOld, CancellationToken ct)
    {
        // Ratings carry a fit for the plans only; themes are judged by rating and membership.
        var doc = ToDocument(cards, meta.Archetypes.Where(a => a.Theme is null).Select(a => a.Id).ToArray());
        var shards = BuildShards(cards, printings);
        var blob = PrintingIdBlob(cards);
        var arenaBlob = arenaIds.ToBytes();
        var textsJson = Texts(cards).ToJson();

        // The version hashes the content only: no version, and no build time.
        var builtAt = meta.BuiltAt;
        doc.Version = "";
        meta.Version = "";
        meta.BuiltAt = "";
        meta.CardCount = cards.Count;
        meta.PrintingCount = printings.Count;
        var cardsBytes = IndexBinary.Write(doc);
        var metaBytes = JsonSerializer.SerializeToUtf8Bytes(meta, IndexJsonContext.Default.IndexMeta);
        var shardBytes = shards.OrderBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => (s.Key, Bytes: JsonSerializer.SerializeToUtf8Bytes(s.Value, IndexJsonContext.Default.DictionaryStringPrintingEntry)))
            .ToList();

        using var sha = SHA256.Create();
        Append(sha, cardsBytes);
        Append(sha, metaBytes);
        Append(sha, blob);
        Append(sha, arenaBlob);
        Append(sha, textsJson);
        foreach (var (_, bytes) in shardBytes) Append(sha, bytes);
        sha.TransformFinalBlock([], 0, 0);
        var version = Convert.ToHexString(sha.Hash!)[..12].ToLowerInvariant();

        doc.Version = version;
        meta.Version = version;
        meta.BuiltAt = builtAt;
        cardsBytes = IndexBinary.WriteGzip(doc);
        var textsBytes = CardTexts.Gzip(textsJson);
        metaBytes = JsonSerializer.SerializeToUtf8Bytes(meta, IndexJsonContext.Default.IndexMeta);

        var versionDir = Path.Combine(outDir, version);
        var printingsDir = Path.Combine(versionDir, "printings");
        Directory.CreateDirectory(printingsDir);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "cards.bin.gz"), cardsBytes, ct);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "meta.json"), metaBytes, ct);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "printing-ids.bin"), blob, ct);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "arena-ids.bin"), arenaBlob, ct);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "texts.json.gz"), textsBytes, ct);
        foreach (var (set, bytes) in shardBytes)
            await File.WriteAllBytesAsync(Path.Combine(printingsDir, set + ".json"), bytes, ct);

        var manifest = new IndexManifest
        {
            Version = version,
            ScryfallUpdatedAt = meta.ScryfallUpdatedAt,
            BuiltAt = meta.BuiltAt,
            CardCount = cards.Count,
            Cards = Describe(version + "/cards.bin.gz", cardsBytes),
            Meta = Describe(version + "/meta.json", metaBytes),
            PrintingIds = Describe(version + "/printing-ids.bin", blob),
            ArenaIds = Describe(version + "/arena-ids.bin", arenaBlob),
            Texts = Describe(version + "/texts.json.gz", textsBytes),
            Sets = shardBytes.Select(s => s.Key).ToArray(),
        };
        Directory.CreateDirectory(outDir);
        await File.WriteAllBytesAsync(Path.Combine(outDir, "manifest.json"), JsonSerializer.SerializeToUtf8Bytes(manifest, IndexJsonContext.Default.IndexManifest), ct);

        if (!keepOld)
        {
            foreach (var dir in Directory.GetDirectories(outDir))
            {
                if (string.Equals(Path.GetFileName(dir), version, StringComparison.Ordinal)) continue;
                if (Path.GetFileName(dir).Length == 12) Directory.Delete(dir, recursive: true);
            }
        }
        return new WrittenIndex(version, versionDir, manifest);
    }

    private static void Append(SHA256 sha, byte[] bytes) => sha.TransformBlock(bytes, 0, bytes.Length, null, 0);

    private static IndexFileInfo Describe(string path, byte[] bytes)
        => new() { Path = path, Bytes = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
}
