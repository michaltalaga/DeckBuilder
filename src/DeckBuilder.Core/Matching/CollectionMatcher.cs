using System.Globalization;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Index;
using DeckBuilder.Core.Model;

namespace DeckBuilder.Core.Matching;

/// <summary>Matches export rows to index cards: Arena id, printing, Scryfall id, exact name, face name, then fuzzy name.</summary>
public sealed class CollectionMatcher
{
    private const int Excluded = -2;

    private readonly CardIndex _index;
    private readonly IPrintingLookup _lookup;
    private readonly ArenaIdMap _arenaIds;

    public CollectionMatcher(CardIndex index, IPrintingLookup? lookup = null, ArenaIdMap? arenaIds = null)
    {
        _index = index;
        _lookup = lookup ?? NullPrintingLookup.Instance;
        _arenaIds = arenaIds ?? ArenaIdMap.Empty;
    }

    public Collection Match(IReadOnlyList<CollectionRow> rows)
    {
        var report = new MatchReport();
        var owned = new Dictionary<int, OwnedCard>();

        foreach (var row in rows)
        {
            report.TotalRows++;
            if (row.Quantity <= 0)
            {
                report.Excluded.Add(new ExcludedRow(row.Line, row.Name, row.Quantity, "zero-quantity"));
                continue;
            }

            var (cardId, method, printingId, distance) = Resolve(row, report);
            if (cardId == Excluded) continue;
            if (cardId < 0)
            {
                if (row.ArenaId is { } unknownArenaId)
                {
                    // An Arena card the index cannot place, by id or by Arena's exact name: a digital-only card.
                    var name = row.Name.Length > 0 ? row.Name : "Arena #" + unknownArenaId.ToString(CultureInfo.InvariantCulture);
                    report.Unmatched.Add(new UnmatchedRow(row.Line, name, row.Quantity, null, 0));
                    continue;
                }
                var (suggestion, d) = Suggest(row.Name);
                report.Unmatched.Add(new UnmatchedRow(row.Line, row.Name, row.Quantity, suggestion, d));
                continue;
            }

            var card = _index.Cards[cardId];
            if (!owned.TryGetValue(cardId, out var entry)) owned[cardId] = entry = new OwnedCard(card);
            entry.Add(new OwnedPrinting(row.Line, printingId ?? row.ScryfallId, row.SetCode, row.CollectorNumber, row.Finish, row.Quantity, method));
            report.MatchedRows++;
            report.MatchedCopies += row.Quantity;
            report.ByMethod[method] = report.ByMethod.GetValueOrDefault(method) + 1;
            if (method == MatchMethod.Fuzzy) report.Fuzzy.Add(new FuzzyMatch(row.Line, row.Name, card, distance));
        }

        var cards = owned.Values.OrderBy(c => c.Card.Id).ToArray();
        report.MatchedCards = cards.Length;
        return new Collection(cards, report);
    }

    private (int cardId, MatchMethod method, string? printingId, int distance) Resolve(CollectionRow row, MatchReport report)
    {
        // 0. MTG Arena card id (grpId). A printing the index has no Arena id for falls back to its name, when Arena gave one.
        if (row.ArenaId is { } arenaId)
        {
            if (_arenaIds.TryResolve(arenaId, out var byArena)) return (byArena, MatchMethod.ArenaId, null, 0);
            if (row.Name.Length == 0) return (-1, MatchMethod.ArenaId, null, 0);
        }

        // 1. Set code + collector number through a printing shard.
        if (row.SetCode is not null && row.CollectorNumber is not null
            && _lookup.TryResolve(row.SetCode, CollectorNumbers.Normalize(row.CollectorNumber), out var byPrinting, out var pid))
            return (byPrinting, MatchMethod.Printing, pid, 0);

        // 2. Scryfall id (resolvable only when the shard of its set is loaded).
        if (row.ScryfallId is not null && _lookup.TryResolveId(row.ScryfallId, out var byId))
            return (byId, MatchMethod.ScryfallId, row.ScryfallId, 0);

        // Token sets ("t" + set code) that have no shard cannot be real cards.
        if (row.SetCode is { Length: 4 } set && set[0] == 't' && !_lookup.HasSet(set))
        {
            report.Excluded.Add(new ExcludedRow(row.Line, row.Name, row.Quantity, "token"));
            return (Excluded, MatchMethod.ExactName, null, 0);
        }

        // 3. Exact normalized name.
        var key = NameKey.Normalize(row.Name);
        var exact = _index.FindByName(key);
        if (exact.Count > 0) return (Pick(exact), MatchMethod.ExactName, null, 0);

        // 4. A single face name of a multi-face card.
        var byFace = _index.FindByFaceName(key);
        if (byFace.Count > 0) return (Pick(byFace), MatchMethod.FaceName, null, 0);

        // Arena names are exact: a near miss is a different, digital-only card, not a typo.
        if (row.ArenaId is not null) return (-1, MatchMethod.ExactName, null, 0);

        // 5. Fuzzy.
        var (fuzzyId, distance) = FindFuzzy(key);
        if (fuzzyId >= 0) return (fuzzyId, MatchMethod.Fuzzy, null, distance);

        return (-1, MatchMethod.ExactName, null, 0);
    }

    private static int Pick(IReadOnlyList<Card> candidates)
        => candidates.OrderBy(c => c.PopularityKey).ThenBy(c => c.Id).First().Id;

    private (int cardId, int distance) FindFuzzy(string key)
    {
        if (key.Length < 3) return (-1, 0);
        var max = key.Length < 8 ? 1 : 2;
        var best = -1;
        var bestDistance = int.MaxValue;
        var runnerUp = int.MaxValue;
        foreach (var (name, ids) in _index.NameEntries)
        {
            if (name.Length == 0 || name[0] != key[0]) continue;
            if (Math.Abs(name.Length - key.Length) > max) continue;
            var d = Levenshtein.Distance(key, name, max);
            if (d > max) continue;
            if (d < bestDistance)
            {
                runnerUp = bestDistance;
                bestDistance = d;
                best = Pick(ids.Select(i => _index.Cards[i]).ToArray());
            }
            else if (d == bestDistance)
            {
                runnerUp = d;
            }
        }
        if (best < 0 || runnerUp <= bestDistance) return (-1, 0);
        return (best, bestDistance);
    }

    private (string? suggestion, int distance) Suggest(string rawName)
    {
        var key = NameKey.Normalize(rawName);
        if (key.Length < 3) return (null, 0);
        var best = "";
        var bestDistance = 4;
        foreach (var (name, ids) in _index.NameEntries)
        {
            if (name.Length == 0 || name[0] != key[0]) continue;
            if (Math.Abs(name.Length - key.Length) > 3) continue;
            var d = Levenshtein.Distance(key, name, 3);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = _index.Cards[ids[0]].Name;
            }
        }
        return best.Length == 0 ? (null, 0) : (best, bestDistance);
    }
}
