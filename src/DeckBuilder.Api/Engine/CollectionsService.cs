using DeckBuilder.Api.Data;
using DeckBuilder.Contracts;
using DeckBuilder.Core.Csv;
using DeckBuilder.Core.Model;
using Microsoft.EntityFrameworkCore;
using Matched = DeckBuilder.Core.Matching.Collection;

namespace DeckBuilder.Api.Engine;

public enum ImportMode
{
    Replace,
    Merge,
}

public enum CardChangeStatus
{
    Done,
    NotFound,
    UnknownCard,
}

public sealed record CardChangeOutcome(CardChangeStatus Status, CardChangeResult? Result = null)
{
    public static readonly CardChangeOutcome NotFound = new(CardChangeStatus.NotFound);
    public static readonly CardChangeOutcome UnknownCard = new(CardChangeStatus.UnknownCard);
}

/// <summary>Per-account collections: piles of owned cards stored by canonical card name.</summary>
public sealed class CollectionsService
{
    public const int MaxCollectionsPerUser = 100;
    public const int MaxCopies = 9999;
    public const int MaxFoundCards = 30;
    public const string CollectionsProviderId = "collections";

    // Rows read for a find query before they are grouped by card name; enough for MaxFoundCards names in practice.
    private const int MaxFoundRows = 500;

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

    public async Task<CollectionSummary> CreateAsync(Guid userId, string name, string kind, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var collection = new Collection { Id = Guid.NewGuid(), UserId = userId, Name = name, Kind = kind, CreatedAt = now, UpdatedAt = now };
        _db.Collections.Add(collection);
        await _db.SaveChangesAsync(ct);
        return new CollectionSummary(collection.Id, collection.Name, collection.Kind, 0, 0, collection.UpdatedAt);
    }

    public async Task<CollectionSummary?> UpdateAsync(Guid userId, Guid id, string name, string kind, CancellationToken ct)
    {
        var collection = await FindAsync(userId, id, ct);
        if (collection is null) return null;
        collection.Name = name;
        collection.Kind = kind;
        collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return await SummaryAsync(collection, ct);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var collection = await FindAsync(userId, id, ct);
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
                existing.Quantity = Math.Min(MaxCopies, mode == ImportMode.Merge ? existing.Quantity + owned.Quantity : owned.Quantity);
                if (mode == ImportMode.Replace || existing.PrintingId is null) existing.PrintingId = printing ?? existing.PrintingId;
            }
            else
            {
                var card = new CollectionCard { Name = name, Quantity = Math.Min(MaxCopies, owned.Quantity), PrintingId = printing };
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

    /// <summary>Adds copies of one card found by name (exact, face or fuzzy).</summary>
    public async Task<CardChangeOutcome> AddCardAsync(Guid userId, Guid id, string name, int quantity, CancellationToken ct)
    {
        var collection = await FindAsync(userId, id, ct);
        if (collection is null) return CardChangeOutcome.NotFound;

        var parsed = new ParsedCollection
        {
            ProviderId = "manual",
            ProviderName = "manual",
            Rows = [new CollectionRow(1, name, quantity, null, null, null, Finish.Unknown, null)],
        };
        var owned = Match(parsed).Cards.FirstOrDefault();
        if (owned is null) return CardChangeOutcome.UnknownCard;

        var stored = await _db.CollectionCards.FirstOrDefaultAsync(k => k.CollectionId == id && k.Name == owned.Card.Name, ct);
        if (stored is null)
        {
            stored = new CollectionCard { CollectionId = id, Name = owned.Card.Name, Quantity = quantity, PrintingId = NullIfEmpty(owned.Card.CanonicalPrintingId) };
            _db.CollectionCards.Add(stored);
        }
        else
        {
            stored.Quantity = Math.Min(MaxCopies, stored.Quantity + quantity);
        }
        collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new CardChangeOutcome(CardChangeStatus.Done, new CardChangeResult(ToCard(stored), await SummaryAsync(collection, ct)));
    }

    /// <summary>Sets the copies of a card in the collection; zero removes it.</summary>
    public async Task<CardChangeOutcome> SetQuantityAsync(Guid userId, Guid id, int cardId, int quantity, CancellationToken ct)
    {
        var stored = await FindCardAsync(userId, id, cardId, ct);
        if (stored is null) return CardChangeOutcome.NotFound;
        if (quantity <= 0) _db.CollectionCards.Remove(stored);
        else stored.Quantity = quantity;
        stored.Collection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return new CardChangeOutcome(CardChangeStatus.Done, new CardChangeResult(quantity <= 0 ? null : ToCard(stored), await SummaryAsync(stored.Collection, ct)));
    }

    /// <summary>Moves copies of a card (at most the copies there are) into another collection of the same user, keeping its printing.</summary>
    public async Task<MoveCardResult?> MoveCardAsync(Guid userId, Guid id, int cardId, Guid targetId, int quantity, CancellationToken ct)
    {
        var stored = await FindCardAsync(userId, id, cardId, ct);
        var target = await FindAsync(userId, targetId, ct);
        if (stored is null || target is null) return null;

        var moved = Math.Clamp(quantity, 1, stored.Quantity);
        var landed = await _db.CollectionCards.FirstOrDefaultAsync(k => k.CollectionId == targetId && k.Name == stored.Name, ct);
        if (landed is null)
        {
            landed = new CollectionCard { CollectionId = targetId, Name = stored.Name, Quantity = moved, PrintingId = stored.PrintingId };
            _db.CollectionCards.Add(landed);
        }
        else
        {
            landed.Quantity = Math.Min(MaxCopies, landed.Quantity + moved);
        }
        var remaining = stored.Quantity - moved;
        if (remaining == 0) _db.CollectionCards.Remove(stored);
        else stored.Quantity = remaining;

        var now = DateTime.UtcNow;
        stored.Collection.UpdatedAt = now;
        target.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        return new MoveCardResult(
            new CardChangeResult(remaining == 0 ? null : ToCard(stored), await SummaryAsync(stored.Collection, ct)),
            new CardChangeResult(ToCard(landed), await SummaryAsync(target, ct)));
    }

    /// <summary>Owned cards whose name contains the query, with the collections holding them, in name order.</summary>
    public async Task<IReadOnlyList<OwnedCardDto>> FindCardsAsync(Guid userId, string query, CancellationToken ct)
    {
        var pattern = "%" + query.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var rows = await _db.CollectionCards.AsNoTracking()
            .Where(k => k.Collection.UserId == userId && EF.Functions.Like(k.Name, pattern, "\\"))
            .OrderBy(k => k.Name)
            .ThenBy(k => k.Collection.Name)
            .Select(k => new { k.Name, k.Quantity, k.PrintingId, k.CollectionId, CollectionName = k.Collection.Name, k.Collection.Kind })
            .Take(MaxFoundRows)
            .ToListAsync(ct);

        var cards = new List<OwnedCardDto>();
        foreach (var group in rows.GroupBy(r => r.Name, StringComparer.Ordinal))
        {
            if (cards.Count == MaxFoundCards) break;
            var places = group.Select(r => new CardPlaceDto(r.CollectionId, r.CollectionName, r.Kind, r.Quantity)).ToList();
            cards.Add(new OwnedCardDto(group.Key, CardImages.UrlFor(group.First().PrintingId), places.Sum(p => p.Quantity), places));
        }
        return cards;
    }

    /// <summary>
    /// Copies of every card the user has, by canonical name. Wishlists hold cards they want rather than have, so they are left out.
    /// </summary>
    public async Task<Dictionary<string, int>> OwnedCopiesAsync(Guid userId, CancellationToken ct)
    {
        var totals = await _db.CollectionCards.AsNoTracking()
            .Where(k => k.Collection.UserId == userId && k.Collection.Kind != CollectionKinds.Wishlist)
            .GroupBy(k => k.Name)
            .Select(g => new { Name = g.Key, Copies = g.Sum(k => k.Quantity) })
            .ToListAsync(ct);
        var owned = new Dictionary<string, int>(totals.Count, StringComparer.Ordinal);
        foreach (var total in totals) owned[total.Name] = total.Copies;
        return owned;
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

    /// <summary>The type a card is listed under: creatures first (artifact and land creatures too), then lands, then the other card types.</summary>
    public static string GroupOf(CardType types)
    {
        if ((types & CardType.Creature) != 0) return "creature";
        if ((types & CardType.Land) != 0) return "land";
        if ((types & CardType.Planeswalker) != 0) return "planeswalker";
        if ((types & CardType.Battle) != 0) return "battle";
        if ((types & CardType.Instant) != 0) return "instant";
        if ((types & CardType.Sorcery) != 0) return "sorcery";
        if ((types & CardType.Artifact) != 0) return "artifact";
        if ((types & CardType.Enchantment) != 0) return "enchantment";
        return "other";
    }

    private Task<Collection?> FindAsync(Guid userId, Guid id, CancellationToken ct)
        => _db.Collections.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);

    private Task<CollectionCard?> FindCardAsync(Guid userId, Guid id, int cardId, CancellationToken ct)
        => _db.CollectionCards.Include(k => k.Collection).FirstOrDefaultAsync(k => k.Id == cardId && k.CollectionId == id && k.Collection.UserId == userId, ct);

    private async Task<CollectionSummary> SummaryAsync(Collection collection, CancellationToken ct)
    {
        var cards = _db.CollectionCards.Where(k => k.CollectionId == collection.Id);
        return new CollectionSummary(collection.Id, collection.Name, collection.Kind, await cards.CountAsync(ct), await cards.SumAsync(k => k.Quantity, ct), collection.UpdatedAt);
    }

    private Matched Match(ParsedCollection parsed)
    {
        _host.Lookup!.Preload(parsed.Rows.Where(r => r.SetCode is not null).Select(r => r.SetCode!));
        return new Core.Matching.CollectionMatcher(_host.Index!, _host.Lookup, _host.ArenaIds).Match(parsed.Rows);
    }

    private CollectionDetail ToDetail(Collection collection)
    {
        var cards = collection.Cards.OrderBy(k => k.Name, StringComparer.Ordinal).Select(ToCard).ToList();
        return new CollectionDetail(collection.Id, collection.Name, collection.Kind, cards.Count, cards.Sum(k => k.Quantity), collection.UpdatedAt, cards);
    }

    private CollectionCardDto ToCard(CollectionCard stored)
    {
        var card = _host.FindCard(stored.Name);
        var printing = stored.PrintingId ?? NullIfEmpty(card?.CanonicalPrintingId);
        return new CollectionCardDto(
            stored.Id,
            stored.Name,
            stored.Quantity,
            card?.ManaCostText ?? "",
            card?.TypeLine ?? "",
            card is null ? Colors.ToCode(Color.None) : Colors.ToCode(card.Identity),
            card?.Cmc ?? 0,
            card is null ? "other" : GroupOf(card.Types),
            CardImages.UrlFor(printing),
            CardImages.UrlFor(printing, "normal"),
            card is { HasBackFace: true } ? CardImages.UrlFor(printing, "normal", back: true) : null);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
