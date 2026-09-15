using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DeckBuilder.Core.Csv;

namespace DeckBuilder.Core.Arena;

/// <summary>Where an Arena import came from, for the match report.</summary>
public sealed record ArenaImportInfo(bool Snapshot, int SnapshotCards, int Decks, int CardPools, IReadOnlyList<string> DeckNames);

/// <summary>Owned MTG Arena cards (grpId → copies) collected from Player.log files or from a compact JSON export.</summary>
public sealed class ArenaCollection
{
    public const string ProviderId = "arena";
    public const string ProviderName = "MTG Arena log";
    /// <summary>Value of the "source" field of the compact JSON form.</summary>
    public const string Source = "mtga-log";

    private readonly Dictionary<int, int> _cards = new();
    private readonly HashSet<string> _deckIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _poolIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _deckNames = new();
    private int _anonymousDecks;
    private int _anonymousPools;

    public IReadOnlyDictionary<int, int> Cards => _cards;

    /// <summary>True when a full collection dump (legacy PlayerInventory.GetPlayerCardsV3) was found.</summary>
    public bool HasSnapshot { get; private set; }

    public int SnapshotCards { get; private set; }

    /// <summary>Distinct decks of the player that contributed cards.</summary>
    public int Decks => _deckIds.Count + _anonymousDecks;

    /// <summary>Distinct limited card pools (draft picks, sealed pools, Jump In packets) that contributed cards.</summary>
    public int CardPools => _poolIds.Count + _anonymousPools;

    /// <summary>Names of the player's own decks (precon placeholders such as "?=?Loc/…" are left out).</summary>
    public IReadOnlyList<string> DeckNames => _deckNames;

    public int Copies => _cards.Values.Sum();

    public ArenaImportInfo Info => new(HasSnapshot, SnapshotCards, Decks, CardPools, _deckNames.ToArray());

    /// <summary>A full collection dump: exact counts.</summary>
    public void AddSnapshot(IReadOnlyDictionary<int, int> cards)
    {
        HasSnapshot = true;
        SnapshotCards = Math.Max(SnapshotCards, cards.Count);
        foreach (var (id, count) in cards) Raise(id, count);
    }

    /// <summary>One deck the player built: its cards are owned at least in these quantities.</summary>
    public void AddDeck(IReadOnlyDictionary<int, int> cards, string? deckId, string? name)
    {
        if (cards.Count == 0) return;
        if (deckId is { Length: > 0 }) _deckIds.Add(deckId);
        else _anonymousDecks++;
        AddName(name);
        foreach (var (id, count) in cards) Raise(id, count);
    }

    /// <summary>A limited card pool (draft picks or a sealed pool): every card in it is owned. The same course repeats across messages, hence the id.</summary>
    public void AddCardPool(IReadOnlyDictionary<int, int> cards, string? poolId = null)
    {
        if (cards.Count == 0) return;
        if (poolId is { Length: > 0 }) _poolIds.Add(poolId);
        else _anonymousPools++;
        foreach (var (id, count) in cards) Raise(id, count);
    }

    /// <summary>Restores a collection written by <see cref="ToJson"/>.</summary>
    internal void Restore(bool snapshot, int snapshotCards, int decks, int cardPools, IEnumerable<string> deckNames, IReadOnlyDictionary<int, int> cards)
    {
        if (snapshot)
        {
            HasSnapshot = true;
            SnapshotCards = Math.Max(SnapshotCards, snapshotCards);
        }
        _anonymousDecks += Math.Max(0, decks);
        _anonymousPools += Math.Max(0, cardPools);
        foreach (var name in deckNames) AddName(name);
        foreach (var (id, count) in cards) Raise(id, count);
    }

    private void AddName(string? name)
    {
        if (name is not { Length: > 0 } || name.StartsWith("?=?", StringComparison.Ordinal)) return;
        if (!_deckNames.Contains(name, StringComparer.Ordinal)) _deckNames.Add(name);
    }

    private void Raise(int arenaId, int count)
    {
        if (arenaId <= 0 || count <= 0) return;
        if (!_cards.TryGetValue(arenaId, out var existing) || count > existing) _cards[arenaId] = count;
    }

    /// <summary>One row per Arena card id, in id order; names are unknown until the id is resolved.</summary>
    public List<CollectionRow> ToRows()
    {
        var rows = new List<CollectionRow>(_cards.Count);
        var line = 0;
        foreach (var id in _cards.Keys.Order())
            rows.Add(new CollectionRow(++line, "", _cards[id], null, null, null, Finish.Unknown, null, id));
        return rows;
    }

    public ParsedCollection ToParsed() => new()
    {
        ProviderId = ProviderId,
        ProviderName = ProviderName,
        Rows = ToRows(),
        Arena = Info,
        Error = _cards.Count == 0 ? "arena-empty" : null,
    };

    /// <summary>
    /// Compact, re-importable form (what the app stores instead of the log):
    /// {"source":"mtga-log","snapshot":false,"snapshotCards":0,"decks":5,"pools":0,"deckNames":[…],"cards":{"75452":2,…}}.
    /// </summary>
    public string ToJson()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("source", Source);
            writer.WriteBoolean("snapshot", HasSnapshot);
            writer.WriteNumber("snapshotCards", SnapshotCards);
            writer.WriteNumber("decks", Decks);
            writer.WriteNumber("pools", CardPools);
            writer.WriteStartArray("deckNames");
            foreach (var name in _deckNames) writer.WriteStringValue(name);
            writer.WriteEndArray();
            writer.WriteStartObject("cards");
            foreach (var id in _cards.Keys.Order()) writer.WriteNumber(id.ToString(CultureInfo.InvariantCulture), _cards[id]);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}

/// <summary>
/// Reads owned cards out of MTG Arena's Player.log (needs "Detailed Logs (Plugin Support)" in the game options).
/// Clients since 2021 no longer log the whole collection, so a log yields: the legacy
/// <c>PlayerInventory.GetPlayerCardsV3</c> dump when present, every deck the player owns (the start-up deck cache,
/// deck saves, event decks and courses; WotC "net decks" and the precon catalog are skipped), limited card pools, and
/// the compact JSON written by <see cref="ArenaCollection.ToJson"/> or a plain {"grpId": count} export of another tool.
/// Deck-derived quantities are the most copies used in one deck, a lower bound of what is owned.
/// </summary>
public sealed partial class ArenaLogParser
{
    private const string LoggerPrefix = "[UnityCrossThreadLogger]";
    private const string SnapshotMarker = "PlayerInventory.GetPlayerCards";
    private const int MaxBlockChars = 16 * 1024 * 1024;
    private const int MaxPendingLines = 40;
    private const int MaxDepth = 64;

    private static readonly string[] DeckMarkers = ["MainDeck", "CardPool", "deckCards", "cardsAdded"];
    private static readonly string[] Zones = ["MainDeck", "Sideboard", "CommandZone", "Companions"];
    private static readonly string[] IdListKeys = ["cardsAdded"];
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 256 };

    private readonly StringBuilder _block = new();
    private int _depth;
    private bool _inString;
    private bool _blockIsSnapshot;
    private bool _pendingSnapshot;
    private int _pendingLines;

    public ArenaLogParser(ArenaCollection? into = null)
    {
        Collection = into ?? new ArenaCollection();
    }

    public ArenaCollection Collection { get; }

    [GeneratedRegex(@"^\s*\{\s*""\d+""\s*:\s*\d+", RegexOptions.CultureInvariant)]
    private static partial Regex NumericDictRegex();

    [GeneratedRegex(@"""source""\s*:\s*""mtga-log""", RegexOptions.CultureInvariant)]
    private static partial Regex SourceRegex();

    /// <summary>True for Player.log content, the compact JSON form, a plain {"grpId": count} object or a [{"grpId":…}] list.</summary>
    public static bool LooksLikeArenaLog(string text)
    {
        if (text.Contains(LoggerPrefix, StringComparison.Ordinal)
            || text.Contains(SnapshotMarker, StringComparison.Ordinal)
            || text.Contains("\"MainDeck\"", StringComparison.Ordinal)
            || text.Contains("\"InventoryInfo\"", StringComparison.Ordinal))
            return true;
        var start = 0;
        while (start < text.Length && (char.IsWhiteSpace(text[start]) || text[start] == '﻿')) start++;
        if (start >= text.Length) return false;
        if (text[start] == '{')
            return NumericDictRegex().IsMatch(text.AsSpan(start)) || (text.Contains(ArenaCollection.Source, StringComparison.Ordinal) && SourceRegex().IsMatch(text));
        if (text[start] == '[') return text.Contains("\"grpId\"", StringComparison.Ordinal);
        return false;
    }

    public static ArenaCollection ParseText(string text, ArenaCollection? into = null)
    {
        var parser = new ArenaLogParser(into);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) parser.Feed(line);
        parser.Finish();
        return parser.Collection;
    }

    /// <summary>Streams a log line by line; several files (Player.log, Player-prev.log) can feed the same collection.</summary>
    public static async Task<ArenaCollection> ParseAsync(TextReader reader, ArenaCollection? into = null, CancellationToken ct = default)
    {
        var parser = new ArenaLogParser(into);
        while (await reader.ReadLineAsync(ct) is { } line) parser.Feed(line);
        parser.Finish();
        return parser.Collection;
    }

    public void Feed(string line)
    {
        if (_depth > 0)
        {
            _block.Append('\n').Append(line);
            _depth += Scan(line);
            if (_block.Length > MaxBlockChars)
            {
                Abandon();
                return;
            }
            if (_depth <= 0)
            {
                var json = _block.ToString();
                var snapshot = _blockIsSnapshot;
                Abandon();
                Handle(json, snapshot);
            }
            return;
        }

        var marker = line.IndexOf(SnapshotMarker, StringComparison.Ordinal);
        if (marker >= 0)
        {
            // Only the response carries cards; the request line is "==> PlayerInventory.GetPlayerCardsV3 {"id":…}".
            _pendingSnapshot = line.Contains("<==", StringComparison.Ordinal);
            _pendingLines = 0;
            if (_pendingSnapshot)
            {
                // "…GetPlayerCardsV3 {"id":6,"payload":{…}}" carries the dump on the marker line; "…GetPlayerCardsV3(12)" on the following ones.
                var at = line.IndexOf('{', marker + SnapshotMarker.Length);
                if (at >= 0) Begin(line, at, snapshot: true);
            }
            return;
        }

        var start = IndexOfJson(line, 0);
        if (start < 0)
        {
            if (_pendingSnapshot && (++_pendingLines > MaxPendingLines || line.Contains("==>", StringComparison.Ordinal) || line.Contains("<==", StringComparison.Ordinal)))
                _pendingSnapshot = false;
            return;
        }
        Begin(line, start, _pendingSnapshot);
    }

    /// <summary>Drops an unfinished multi-line block; call after the last line.</summary>
    public void Finish()
    {
        Abandon();
        _pendingSnapshot = false;
    }

    private void Begin(string line, int start, bool snapshot)
    {
        if (snapshot) _pendingSnapshot = false;
        _inString = false;
        var depth = Scan(line.AsSpan(start));
        if (depth <= 0)
        {
            Handle(line.Substring(start), snapshot);
            return;
        }
        _block.Clear();
        _block.Append(line, start, line.Length - start);
        _depth = depth;
        _blockIsSnapshot = snapshot;
    }

    private void Abandon()
    {
        _block.Clear();
        _depth = 0;
        _inString = false;
        _blockIsSnapshot = false;
    }

    /// <summary>Net change of bracket depth over the span, ignoring brackets inside JSON strings.</summary>
    private int Scan(ReadOnlySpan<char> s)
    {
        var depth = 0;
        var escape = false;
        foreach (var ch in s)
        {
            if (_inString)
            {
                if (escape) escape = false;
                else if (ch == '\\') escape = true;
                else if (ch == '"') _inString = false;
                continue;
            }
            switch (ch)
            {
                case '"': _inString = true; break;
                case '{' or '[': depth++; break;
                case '}' or ']': depth--; break;
            }
        }
        _inString = false; // JSON strings never span lines
        return depth;
    }

    /// <summary>Index of the JSON value on a log line: bare JSON, or after "[UnityCrossThreadLogger]==> Method " / "<== Method(id) ".</summary>
    private static int IndexOfJson(string line, int from)
    {
        var i = from;
        while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
        if (i >= line.Length) return -1;
        if (string.CompareOrdinal(line, i, LoggerPrefix, 0, LoggerPrefix.Length) == 0) i += LoggerPrefix.Length;
        while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
        if (i >= line.Length) return -1;
        if (line[i] is '{' or '[') return i;
        if (i + 3 <= line.Length && (string.CompareOrdinal(line, i, "==>", 0, 3) == 0 || string.CompareOrdinal(line, i, "<==", 0, 3) == 0))
            return line.IndexOf('{', i);
        return -1;
    }

    private void Handle(string json, bool snapshot)
    {
        var deckLike = ContainsAny(json, DeckMarkers);
        var cardLike = snapshot || LooksLikeCardJson(json);
        if (!deckLike && !cardLike) return;
        try
        {
            using var doc = JsonDocument.Parse(json, DocumentOptions);
            var root = doc.RootElement;
            if (cardLike && ImportCardJson(root)) return;
            if (deckLike) Walk(root, null, null, 0);
        }
        catch (JsonException)
        {
            // Not JSON after all (log noise); ignore.
        }
    }

    private static bool LooksLikeCardJson(string json)
    {
        if (json.Length == 0) return false;
        if (json[0] == '{')
            return NumericDictRegex().IsMatch(json) || (json.Contains(ArenaCollection.Source, StringComparison.Ordinal) && SourceRegex().IsMatch(json));
        return json[0] == '[' && json.Contains("\"grpId\"", StringComparison.Ordinal);
    }

    /// <summary>The compact JSON of <see cref="ArenaCollection.ToJson"/>, or a full collection dump in any known shape.</summary>
    private bool ImportCardJson(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("source", out var source)
            && source.ValueKind == JsonValueKind.String && source.GetString() == ArenaCollection.Source)
        {
            var cards = new Dictionary<int, int>();
            if (root.TryGetProperty("cards", out var cardsElement)) TryReadCards(cardsElement, out cards);
            var names = new List<string>();
            if (root.TryGetProperty("deckNames", out var deckNames) && deckNames.ValueKind == JsonValueKind.Array)
            {
                foreach (var n in deckNames.EnumerateArray())
                    if (n.ValueKind == JsonValueKind.String) names.Add(n.GetString()!);
            }
            Collection.Restore(IsTrue(root, "snapshot"), GetInt(root, "snapshotCards"), GetInt(root, "decks"), GetInt(root, "pools"), names, cards);
            return true;
        }
        if (TryReadCards(root, out var snapshot))
        {
            Collection.AddSnapshot(snapshot);
            return true;
        }
        return false;
    }

    /// <summary>Accepts {"grpId": n}, {"payload": {…}}, {"payload": "<json>"}, {"cards": …} and [{"grpId": …, "count"|"quantity"|"owned": n}].</summary>
    private static bool TryReadCards(JsonElement e, out Dictionary<int, int> cards)
    {
        cards = new Dictionary<int, int>();
        for (var unwrap = 0; unwrap < 4 && e.ValueKind == JsonValueKind.Object; unwrap++)
        {
            if (e.TryGetProperty("payload", out var payload))
            {
                if (payload.ValueKind == JsonValueKind.String)
                {
                    try
                    {
                        using var inner = JsonDocument.Parse(payload.GetString()!, DocumentOptions);
                        return TryReadCards(inner.RootElement, out cards);
                    }
                    catch (JsonException)
                    {
                        return false;
                    }
                }
                e = payload;
                continue;
            }
            if (TryGetAny(e, out var nested, "cards", "Cards"))
            {
                e = nested;
                continue;
            }
            break;
        }

        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var total = 0;
                foreach (var property in e.EnumerateObject())
                {
                    total++;
                    if (int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && TryGetInt32(property.Value, out var n))
                        cards[id] = n;
                }
                return cards.Count > 0 && cards.Count * 10 >= total * 9;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) return false;
                    if (TryGetInt(item, out var id, "grpId", "GrpId", "cardId", "CardId", "arenaId", "arena_id", "id")
                        && TryGetInt(item, out var n, "count", "Count", "quantity", "Quantity", "owned", "Owned", "qty"))
                        cards[id] = Math.Max(cards.GetValueOrDefault(id), n);
                }
                return cards.Count > 0;
            default:
                return false;
        }
    }

    private void Walk(JsonElement e, string? key, DeckContext? context, int depth)
    {
        if (depth > MaxDepth) return;
        switch (e.ValueKind)
        {
            case JsonValueKind.Array:
                // Catalogs of decks the player does not own.
                if (key is "PreconDecks" or "NetDecks") return;
                if (key is not null && Array.IndexOf(IdListKeys, key) >= 0 && TryReadIdList(e, out var pool))
                {
                    Collection.AddCardPool(pool);
                    return;
                }
                foreach (var item in e.EnumerateArray()) Walk(item, key, context, depth + 1);
                return;
            case JsonValueKind.Object:
                break;
            default:
                return;
        }

        // The start-up cache lists every deck's cards under DecksInternal (keyed by deck id) and keeps names and
        // the net-deck flag in DeckSummaries.
        if (e.TryGetProperty("DeckSummaries", out var summaries) && summaries.ValueKind == JsonValueKind.Array)
            context = ReadSummaries(summaries, context);

        string? bodyKey = null;
        if (TryGetDeckBody(e, out var body, out bodyKey))
        {
            // {"Summary":{…},"Deck":{…}} (deck saves, event decks) or {"CourseDeckSummary":{…},"CourseDeck":{…}} (courses).
            JsonElement? summary = TryGetAny(e, out var s, "Summary", "CourseDeckSummary") && s.ValueKind == JsonValueKind.Object ? s : null;
            AddDeck(body, summary, key, context);
        }
        else if (e.TryGetProperty("MainDeck", out var main) && main.ValueKind == JsonValueKind.Array)
        {
            AddDeck(e, null, key, context);
            return;
        }
        else if (e.TryGetProperty("deckCards", out var deckCards) && TryReadIdList(deckCards, out var counted))
        {
            // Match-service deck submissions: flat grpId lists with one entry per copy.
            if (e.TryGetProperty("sideboardCards", out var side) && TryReadIdList(side, out var sideCounted))
                foreach (var (id, n) in sideCounted) counted[id] = counted.GetValueOrDefault(id) + n;
            Collection.AddDeck(counted, GetString(e, "deckId", "DeckId"), GetString(e, "name", "Name"));
            return;
        }

        // A limited course lists the cards the player picked or opened; the same course appears in many messages.
        if (e.TryGetProperty("CardPool", out var cardPool) && TryReadIdList(cardPool, out var poolCards))
            Collection.AddCardPool(poolCards, GetString(e, "CourseId", "courseId"));

        foreach (var property in e.EnumerateObject())
        {
            if (bodyKey is not null && (property.Name == bodyKey || property.Name is "Summary" or "CourseDeckSummary")) continue;
            if (property.Name == "CardPool") continue;
            var value = property.Value;
            if (value.ValueKind == JsonValueKind.String && property.Name is "request" or "payload")
            {
                // Requests embed their JSON as a string: "request":"{\"Summary\":…,\"Deck\":…}".
                var text = value.GetString()!;
                if (text.Length > 1 && text[0] is '{' or '[' && ContainsAny(text, DeckMarkers))
                {
                    try
                    {
                        using var inner = JsonDocument.Parse(text, DocumentOptions);
                        Walk(inner.RootElement, property.Name, context, depth + 1);
                    }
                    catch (JsonException)
                    {
                    }
                }
                continue;
            }
            Walk(value, property.Name, context, depth + 1);
        }
    }

    private static bool TryGetDeckBody(JsonElement e, out JsonElement body, out string? key)
    {
        foreach (var name in (string[])["Deck", "CourseDeck"])
        {
            if (e.TryGetProperty(name, out body) && body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("MainDeck", out var main) && main.ValueKind == JsonValueKind.Array)
            {
                key = name;
                return true;
            }
        }
        body = default;
        key = null;
        return false;
    }

    private void AddDeck(JsonElement body, JsonElement? summary, string? key, DeckContext? context)
    {
        if (IsTrue(body, "IsNetDeck") || (summary is { } s && IsTrue(s, "IsNetDeck"))) return;
        var id = GetString(summary, "DeckId", "DeckIdInternal") ?? GetString(body, "DeckId", "DeckIdInternal")
                 ?? (key is not null && Guid.TryParse(key, out _) ? key : null);
        if (id is not null && context is not null && context.NetDecks.Contains(id)) return;
        var name = GetString(summary, "Name") ?? GetString(body, "Name");
        if (name is null && id is not null && context is not null && context.Names.TryGetValue(id, out var summaryName)) name = summaryName;

        var cards = new Dictionary<int, int>();
        foreach (var zone in Zones)
        {
            if (body.TryGetProperty(zone, out var list) && list.ValueKind == JsonValueKind.Array) AddEntries(list, cards);
        }
        Collection.AddDeck(cards, id, name);
    }

    /// <summary>Deck zone entries: {"cardId": 75452, "quantity": 2} objects or one plain grpId per copy.</summary>
    private static void AddEntries(JsonElement list, Dictionary<int, int> cards)
    {
        foreach (var item in list.EnumerateArray())
        {
            if (TryGetInt32(item, out var plain))
            {
                cards[plain] = cards.GetValueOrDefault(plain) + 1;
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!TryGetInt(item, out var id, "cardId", "grpId", "GrpId", "CardId", "id")) continue;
            var quantity = TryGetInt(item, out var q, "quantity", "Quantity", "count", "Count") ? q : 1;
            if (quantity > 0) cards[id] = cards.GetValueOrDefault(id) + quantity;
        }
    }

    /// <summary>A flat list of grpIds (one per copy) → counts. False when the array holds anything but integers.</summary>
    private static bool TryReadIdList(JsonElement e, out Dictionary<int, int> counts)
    {
        counts = new Dictionary<int, int>();
        if (e.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in e.EnumerateArray())
        {
            if (!TryGetInt32(item, out var id)) return false;
            counts[id] = counts.GetValueOrDefault(id) + 1;
        }
        return true;
    }

    /// <summary>Deck ids of WotC's net decks (not owned) and deck names, both taken from a DeckSummaries array.</summary>
    private sealed class DeckContext
    {
        public HashSet<string> NetDecks { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static DeckContext ReadSummaries(JsonElement summaries, DeckContext? existing)
    {
        var context = existing ?? new DeckContext();
        foreach (var summary in summaries.EnumerateArray())
        {
            if (summary.ValueKind != JsonValueKind.Object) continue;
            var id = GetString(summary, "DeckIdInternal", "DeckId");
            if (id is null) continue;
            if (IsTrue(summary, "IsNetDeck")) context.NetDecks.Add(id);
            if (GetString(summary, "Name") is { } name) context.Names.TryAdd(id, name);
        }
        return context;
    }

    private static bool ContainsAny(string text, string[] needles)
    {
        foreach (var needle in needles)
            if (text.Contains(needle, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool TryGetAny(JsonElement e, out JsonElement value, params string[] names)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in names)
                if (e.TryGetProperty(name, out value)) return true;
        }
        value = default;
        return false;
    }

    private static bool IsTrue(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? GetString(JsonElement? e, params string[] names)
    {
        if (e is not { ValueKind: JsonValueKind.Object } obj) return null;
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
        }
        return null;
    }

    private static int GetInt(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && TryGetInt32(v, out var n) ? n : 0;

    private static bool TryGetInt(JsonElement e, out int value, params string[] names)
    {
        foreach (var name in names)
        {
            if (e.TryGetProperty(name, out var v) && TryGetInt32(v, out value)) return true;
        }
        value = 0;
        return false;
    }

    private static bool TryGetInt32(JsonElement v, out int value)
    {
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetInt32(out value);
        if (v.ValueKind == JsonValueKind.String) return int.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        value = 0;
        return false;
    }
}
