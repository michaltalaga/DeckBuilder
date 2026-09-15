using System.Buffers.Binary;

namespace DeckBuilder.Core.Index;

/// <summary>
/// MTG Arena card ids (grpId) → card index, built from Scryfall's <c>arena_id</c> of every printing of an indexed card.
/// Serialized as little-endian int32 pairs (arena id, card index) sorted by arena id (<c>arena-ids.bin</c>).
/// </summary>
public sealed class ArenaIdMap
{
    public static readonly ArenaIdMap Empty = new([], []);

    private readonly int[] _arenaIds;
    private readonly int[] _cardIds;

    private ArenaIdMap(int[] arenaIds, int[] cardIds)
    {
        _arenaIds = arenaIds;
        _cardIds = cardIds;
    }

    public int Count => _arenaIds.Length;

    public bool TryResolve(int arenaId, out int cardId)
    {
        var i = Array.BinarySearch(_arenaIds, arenaId);
        if (i >= 0)
        {
            cardId = _cardIds[i];
            return true;
        }
        cardId = -1;
        return false;
    }

    /// <summary>Builds a map from pairs; when an arena id repeats, the first pair wins.</summary>
    public static ArenaIdMap FromPairs(IEnumerable<(int ArenaId, int CardId)> pairs)
    {
        var seen = new Dictionary<int, int>();
        foreach (var (arenaId, cardId) in pairs) seen.TryAdd(arenaId, cardId);
        var arenaIds = seen.Keys.ToArray();
        Array.Sort(arenaIds);
        var cardIds = new int[arenaIds.Length];
        for (var i = 0; i < arenaIds.Length; i++) cardIds[i] = seen[arenaIds[i]];
        return new ArenaIdMap(arenaIds, cardIds);
    }

    public static ArenaIdMap Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % 8 != 0) throw new ArgumentException("Arena id blob length must be a multiple of 8.", nameof(bytes));
        var n = bytes.Length / 8;
        var pairs = new (int ArenaId, int CardId)[n];
        for (var i = 0; i < n; i++)
        {
            pairs[i] = (
                BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i * 8, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i * 8 + 4, 4)));
        }
        return FromPairs(pairs);
    }

    public byte[] ToBytes()
    {
        var bytes = new byte[_arenaIds.Length * 8];
        for (var i = 0; i < _arenaIds.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 8, 4), _arenaIds[i]);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 8 + 4, 4), _cardIds[i]);
        }
        return bytes;
    }
}
