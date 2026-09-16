using System.Globalization;
using System.Text.Json;
using DeckBuilder.ArenaRecorder.Parsing;

namespace DeckBuilder.ArenaRecorder.Recording;

/// <summary>
/// The account side of the log: inventory (currencies, wildcards, vault, tokens, boosters, cosmetics
/// and every change with the cards it granted), decks, rank and event courses.
/// Arena has not logged the full card collection since 2021; what the log offers is recorded here.
/// </summary>
public sealed class AccountTracker : IDisposable
{
    private readonly string _sessionId;
    private readonly string _decksPath;
    private readonly LatestStore _latest;
    private readonly IReporter _reporter;
    private readonly JsonLinesWriter _inventory;
    private readonly OrderedDictionary<string, DeckState> _decks = new(StringComparer.Ordinal);
    private bool _decksDirty;
    private DateTimeOffset? _decksTime;
    private JsonElement? _combinedRank;
    private JsonElement? _season;

    public AccountTracker(string sessionId, string sessionDirectory, LatestStore latest, IReporter reporter)
    {
        _sessionId = sessionId;
        _decksPath = Path.Combine(sessionDirectory, "decks.json");
        _latest = latest;
        _reporter = reporter;
        _inventory = new JsonLinesWriter(Path.Combine(sessionDirectory, "inventory.jsonl"), append: false);
    }

    public int InventoryRecords { get; private set; }

    public int DeckCount => _decks.Count;

    public void Observe(RecordedEvent e)
    {
        var data = e.Data;
        if (data.ValueKind != JsonValueKind.Object) return;
        var method = e.Entry.Method;
        if (e.Kind == LogEntryKind.Response)
        {
            if (data.TryGet("InventoryInfo", out var inventory) || data.TryGet("DTO_InventoryInfo", out inventory))
                RecordInventory(e, inventory);
            switch (method)
            {
                case "StartHook":
                    // Deck contents are only sent when the client's deck cache is out of date; summaries always come.
                    ReadSummaries(data, "DeckSummaries", e.Time);
                    if (data.TryGet("DecksInternal", out var decks) && decks.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var deck in decks.EnumerateObject()) Deck(deck.Name).Deck = deck.Value.Clone();
                        Changed(e.Time);
                    }
                    break;
                case "DeckGetDeckSummariesV3":
                    ReadSummaries(data, "Summaries", e.Time);
                    break;
                case "RankGetCombinedRankInfo":
                    ReadRank(e, data);
                    break;
                case "RankGetSeasonAndRankDetails":
                    _season = data.Clone();
                    WriteLatestRank(e.Time);
                    break;
                case "EventGetCoursesV2":
                    _latest.Set("courses", _sessionId, e.Time, writer =>
                    {
                        writer.WritePropertyName("courses");
                        (data.TryGet("Courses", out var courses) ? courses : data).WriteTo(writer);
                    });
                    break;
            }
        }
        else if (e.Kind == LogEntryKind.Request)
        {
            switch (method)
            {
                case "DeckUpsertDeckV3" when data.TryGet("Summary", out var summary) && summary.GetStringOrNull("DeckId") is { } id:
                    var state = Deck(id);
                    state.Summary = summary.Clone();
                    if (data.TryGet("Deck", out var cards)) state.Deck = cards.Clone();
                    state.UpdatedAt = e.Time;
                    Changed(e.Time);
                    if (e.IsLive) _reporter.Happened(e.Time, $"Deck saved: {state.Name ?? id}");
                    break;
                case "DeckDeleteDeck" when data.GetStringOrNull("DeckId") is { } deletedId:
                    var name = _decks.TryGetValue(deletedId, out var deleted) ? deleted.Name : null;
                    _decks.Remove(deletedId);
                    Changed(e.Time);
                    if (e.IsLive) _reporter.Happened(e.Time, $"Deck deleted: {name ?? deletedId}");
                    break;
            }
        }
    }

    /// <summary>Writes decks.json and the latest files when something changed.</summary>
    public void Flush()
    {
        _inventory.Flush();
        if (!_decksDirty) return;
        _decksDirty = false;
        JsonFiles.WriteAtomically(_decksPath, writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema", 1);
            writer.WriteString("session", _sessionId);
            writer.WriteTime("time", _decksTime);
            WriteDecks(writer);
            writer.WriteEndObject();
        });
        _latest.Set("decks", _sessionId, _decksTime, WriteDecks);
    }

    public void Dispose() => _inventory.Dispose();

    private void RecordInventory(RecordedEvent e, JsonElement inventory)
    {
        InventoryRecords++;
        _inventory.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("seq", e.Seq);
            writer.WriteTime("time", e.Time);
            writer.WriteOptional("source", e.Entry.Method);
            writer.WritePropertyName("inventory");
            inventory.WriteTo(writer);
            writer.WriteEndObject();
        });
        _latest.Set("inventory", _sessionId, e.Time, writer =>
        {
            writer.WriteOptional("source", e.Entry.Method);
            writer.WritePropertyName("inventory");
            inventory.WriteTo(writer);
        });
        if (!e.IsLive) return;
        foreach (var change in inventory.ArrayOrEmpty("Changes"))
            _reporter.Happened(e.Time, $"Inventory ({change.GetStringOrNull("Source") ?? "change"}): {DescribeChange(change)}");
    }

    private static string DescribeChange(JsonElement change)
    {
        var parts = new List<string>();
        foreach (var (property, label) in new[] { ("InventoryGold", "gold"), ("InventoryGems", "gems") })
        {
            if (change.GetLongOrNull(property) is { } delta and not 0) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{delta:+#;-#} {label}"));
        }
        var cards = change.ArrayOrEmpty("GrantedCards").Count();
        if (cards > 0) parts.Add(cards == 1 ? "1 card" : $"{cards} cards");
        var boosters = change.ArrayOrEmpty("Boosters").Count();
        if (boosters > 0) parts.Add(boosters == 1 ? "1 booster" : $"{boosters} boosters");
        foreach (var property in new[] { "ArtStyles", "Avatars", "Sleeves", "Pets", "Emotes", "Titles" })
        {
            var count = change.ArrayOrEmpty(property).Count();
            if (count > 0) parts.Add($"{count} {property.ToLowerInvariant()}");
        }
        return parts.Count == 0 ? "updated" : string.Join(", ", parts);
    }

    /// <summary>A summary list is the whole list of decks: decks missing from it were deleted.</summary>
    private void ReadSummaries(JsonElement data, string property, DateTimeOffset? time)
    {
        if (!data.TryGet(property, out var summaries) || summaries.ValueKind != JsonValueKind.Array) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var summary in summaries.EnumerateArray())
        {
            if ((summary.GetStringOrNull("DeckId") ?? summary.GetStringOrNull("DeckIdInternal")) is not { } id) continue;
            Deck(id).Summary = summary.Clone();
            seen.Add(id);
        }
        foreach (var id in _decks.Keys.Where(id => !seen.Contains(id)).ToList()) _decks.Remove(id);
        Changed(time);
    }

    private void ReadRank(RecordedEvent e, JsonElement data)
    {
        var before = _combinedRank is { } previous ? DescribeRank(previous) : null;
        _combinedRank = data.Clone();
        WriteLatestRank(e.Time);
        var after = DescribeRank(data);
        if (e.IsLive && before != after) _reporter.Happened(e.Time, $"Rank: {after}");
    }

    private void WriteLatestRank(DateTimeOffset? time)
    {
        _latest.Set("rank", _sessionId, time, writer =>
        {
            if (_combinedRank is { } combined)
            {
                writer.WritePropertyName("combined");
                combined.WriteTo(writer);
            }
            if (_season is { } season)
            {
                writer.WritePropertyName("season");
                season.WriteTo(writer);
            }
        });
    }

    private static string DescribeRank(JsonElement rank)
    {
        static string Part(JsonElement rank, string prefix)
        {
            var rankClass = rank.GetStringOrNull(prefix + "Class");
            var level = rank.GetIntOrNull(prefix + "Level");
            var won = rank.GetIntOrNull(prefix + "MatchesWon");
            var lost = rank.GetIntOrNull(prefix + "MatchesLost");
            var text = rankClass is null ? level is null ? "?" : $"level {level}" : level is null ? rankClass : $"{rankClass} {level}";
            return won is null && lost is null ? text : $"{text} ({won ?? 0}-{lost ?? 0})";
        }
        return $"constructed {Part(rank, "constructed")} · limited {Part(rank, "limited")}";
    }

    private void WriteDecks(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("decks");
        foreach (var (id, deck) in _decks)
        {
            writer.WriteStartObject();
            writer.WriteString("deckId", id);
            writer.WriteOptional("name", deck.Name);
            writer.WriteOptional("format", deck.Format);
            writer.WriteTime("updatedAt", deck.UpdatedAt);
            if (deck.Summary is { } summary)
            {
                writer.WritePropertyName("summary");
                summary.WriteTo(writer);
            }
            if (deck.Deck is { } cards)
            {
                writer.WritePropertyName("deck");
                cards.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private DeckState Deck(string id)
    {
        if (!_decks.TryGetValue(id, out var state)) _decks.Add(id, state = new DeckState());
        return state;
    }

    private void Changed(DateTimeOffset? time)
    {
        _decksDirty = true;
        _decksTime = time ?? _decksTime;
    }

    private sealed class DeckState
    {
        public JsonElement? Summary { get; set; }
        public JsonElement? Deck { get; set; }
        public DateTimeOffset? UpdatedAt { get; set; }

        public string? Name => Summary?.GetStringOrNull("Name");

        public string? Format => Summary is { } summary
            ? summary.ArrayOrEmpty("Attributes").Where(a => a.GetStringOrNull("name") == "Format").Select(a => a.GetStringOrNull("value")).FirstOrDefault()
            : null;
    }
}
