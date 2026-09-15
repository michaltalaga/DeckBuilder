using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using Microsoft.EntityFrameworkCore;
using Matched = DeckBuilder.Core.Matching.Collection;

namespace DeckBuilder.Api.Engine;

public enum ImportMode
{
    Replace,
    Merge,
}

public sealed record SetCardOutcome(bool CollectionFound, bool CardKnown, CollectionCardDto? Card);

/// <summary>Per-account collections: piles of owned cards stored by canonical card name.</summary>
public sealed class CollectionsService
{
    public const int MaxCollectionsPerUser = 100;
    public const string CollectionsProviderId = "collections";

    private readonly AppDbContext _db;
    private readonly IndexHost _host;

    public CollectionsService(AppDbContext db, IndexHost host)
    {
        _db = db;
        _host = host;
    }

    public async Task<IReadOnlyList<CollectionSummary>> ListAsync(Guid userId, CancellationToken ct)
        => await _db.Collections.AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .Select(c => new CollectionSummary(c.Id, c.Name, c.Kind, c.Cards.Count, c.Cards.Sum(k => k.Quantity), c.UpdatedAt))
            .ToListAsync(ct);

    public Task<int> CountAsync(Guid userId, CancellationToken ct) => _db.Collections.CountAsync(c => c.UserId == userId, ct);

    /// <summary>False when the session cookie outlived its account row (database reset); the client should sign in again.</summary>
    public Task<bool> UserExistsAsync(Guid userId, CancellationToken ct) => _db.Users.AnyAsync(u => u.Id == userId, ct);

    public async Task<CollectionDetail?> GetAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var collection = await _db.Collections.AsNoTracking().Include(c => c.Cards).FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
        return collection is null ? null : ToDetail(collection);
    }

    public async Task<CollectionDetail> CreateAsync(Guid userId, string name, string kind, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var collection = new Collection { Id = Guid.NewGuid(), UserId = userId, Name = name, Kind = kind, CreatedAt = now, UpdatedAt = now };
        _db.Collections.Add(collection);
        await _db.SaveChangesAsync(ct);
        return ToDetail(collection);
    }

    public async Task<CollectionDetail?> UpdateAsync(Guid userId, Guid id, string name, string kind, CancellationToken ct)
    {
        var collection = await _db.Collections.Include(c => c.Cards).FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
        if (collection is null) return null;
        collection.Name = name;
        collection.Kind = kind;
        collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ToDetail(collection);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var collection = await _db.Collections.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
        if (collection is null) return false;
        _db.Collections.Remove(collection);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Matches the parsed rows against the index and stores the matched cards; unmatched rows are only reported.</summary>
    public async Task<ImportResult?> ImportAsync(Guid userId, Guid id, ParsedCollection parsed, ImportMode mode, CancellationToken ct)
    {
        var collection = await _db.Collections.Include(c => c.Cards).FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
        if (collection is null) return null;

        var matched = Match(parsed);
        var byName = collection.Cards.ToDictionary(k => k.Name, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owned in matched.Cards)
        {
            var name = owned.Card.Name;
            var printing = owned.PreferredPrintingId ?? NullIfEmpty(owned.Card.CanonicalPrintingId);
            seen.Add(name);
            if (byName.TryGetValue(name, out var existing))
            {
                existing.Quantity = mode == ImportMode.Merge ? existing.Quantity + owned.Quantity : owned.Quantity;
                if (mode == ImportMode.Replace || existing.PrintingId is null) existing.PrintingId = printing ?? existing.PrintingId;
            }
            else
            {
                var card = new CollectionCard { Name = name, Quantity = owned.Quantity, PrintingId = printing };
                collection.Cards.Add(card);
                byName[name] = card;
            }
        }
        if (mode == ImportMode.Replace)
        {
            foreach (var stale in collection.Cards.Where(k => !seen.Contains(k.Name)).ToList())
            {
                collection.Cards.Remove(stale);
                _db.CollectionCards.Remove(stale);
            }
        }
        collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new ImportResult(DeckMapper.ToParsedInfo(parsed), DeckMapper.ToReport(matched.Report), ToDetail(collection));
    }

    /// <summary>Sets the copies of one card found by name (exact, face or fuzzy); zero copies removes it.</summary>
    public async Task<SetCardOutcome> SetCardAsync(Guid userId, Guid id, string name, int quantity, CancellationToken ct)
    {
        var collection = await _db.Collections.Include(c => c.Cards).FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
        if (collection is null) return new SetCardOutcome(false, false, null);

        var parsed = new ParsedCollection
        {
            ProviderId = "manual",
            ProviderName = "manual",
            Rows = [new CollectionRow(1, name, Math.Max(1, quantity), null, null, null, Finish.Unknown, null)],
        };
        var owned = Match(parsed).Cards.FirstOrDefault();
        if (owned is null) return new SetCardOutcome(true, false, null);

        var existing = collection.Cards.FirstOrDefault(k => string.Equals(k.Name, owned.Card.Name, StringComparison.Ordinal));
        if (quantity <= 0)
        {
            if (existing is not null)
            {
                collection.Cards.Remove(existing);
                _db.CollectionCards.Remove(existing);
                collection.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
            return new SetCardOutcome(true, true, null);
        }
        if (existing is null)
        {
            existing = new CollectionCard { Name = owned.Card.Name, Quantity = quantity, PrintingId = NullIfEmpty(owned.Card.CanonicalPrintingId) };
            collection.Cards.Add(existing);
        }
        else
        {
            existing.Quantity = quantity;
        }
        collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new SetCardOutcome(true, true, ToCard(existing));
    }

    public async Task<bool> RemoveCardAsync(Guid userId, Guid id, int cardId, CancellationToken ct)
    {
        var card = await _db.CollectionCards.Include(k => k.Collection)
            .FirstOrDefaultAsync(k => k.Id == cardId && k.CollectionId == id && k.Collection.UserId == userId, ct);
        if (card is null) return false;
        _db.CollectionCards.Remove(card);
        card.Collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The cards of the given collections added up by name, as rows for the engine. Collections of other users are ignored.</summary>
    public async Task<List<CollectionRow>> RowsAsync(Guid userId, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var totals = await _db.CollectionCards.AsNoTracking()
            .Where(k => ids.Contains(k.CollectionId) && k.Collection.UserId == userId)
            .GroupBy(k => k.Name)
            .Select(g => new { Name = g.Key, Quantity = g.Sum(k => k.Quantity) })
            .OrderBy(x => x.Name)
            .ToListAsync(ct);
        var rows = new List<CollectionRow>(totals.Count);
        foreach (var total in totals)
            rows.Add(new CollectionRow(rows.Count + 1, total.Name, total.Quantity, null, null, null, Finish.Unknown, null));
        return rows;
    }

    private Matched Match(ParsedCollection parsed)
    {
        _host.Lookup!.Preload(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
        return new Core.Matching.CollectionMatcher(_host.Index!, _host.Lookup, _host.ArenaIds).Match(parsed.Rows);
    }

    private static CollectionDetail ToDetail(Collection collection)
    {
        var cards = collection.Cards.OrderBy(k => k.Name, StringComparer.Ordinal).Select(ToCard).ToList();
        return new CollectionDetail(collection.Id, collection.Name, collection.Kind, cards.Count, cards.Sum(k => k.Quantity), collection.UpdatedAt, cards);
    }

    private static CollectionCardDto ToCard(CollectionCard card)
        => new(card.Id, card.Name, card.Quantity, CardImages.UrlFor(card.PrintingId));

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
