namespace DeckBuilder.Api.Data;

/// <summary>An account. One user may have several external logins (Google today, others later).</summary>
public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? AvatarUrl { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastLoginAt { get; set; }
    public List<ExternalLogin> Logins { get; set; } = new();
}

/// <summary>Link between an account and an identity at an external provider ("google" + subject id).</summary>
public class ExternalLogin
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string Provider { get; set; } = "";
    public string ProviderKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>A pile of cards the user owns: a built deck, a binder, a trade box. A physical copy lives in exactly one collection.</summary>
public class Collection
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string Name { get; set; } = "";
    /// <summary>One of <see cref="CollectionKinds.All"/>.</summary>
    public string Kind { get; set; } = CollectionKinds.Binder;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<CollectionCard> Cards { get; set; } = new();
}

/// <summary>Copies of one card in a collection, stored by canonical card name.</summary>
public class CollectionCard
{
    public int Id { get; set; }
    public Guid CollectionId { get; set; }
    public Collection Collection { get; set; } = null!;
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    /// <summary>Scryfall id of the printing to show: the matched one when the import had it, else the canonical printing.</summary>
    public string? PrintingId { get; set; }
}

public static class CollectionKinds
{
    public const string Deck = "deck";
    public const string Binder = "binder";
    public const string Trade = "trade";
    public const string Wishlist = "wishlist";
    public const string Other = "other";

    public static readonly string[] All = [Deck, Binder, Trade, Wishlist, Other];

    public static bool IsValid(string? kind) => kind is not null && Array.IndexOf(All, kind) >= 0;
}
