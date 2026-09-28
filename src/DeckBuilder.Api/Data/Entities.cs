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

/// <summary>A guide or review Claude wrote, stored by the hash of everything it was written from, and shared by every user.</summary>
public class AiAnswer
{
    public string Key { get; set; } = "";
    /// <summary>"guide" or "review".</summary>
    public string Kind { get; set; } = "";
    /// <summary>The user it was written for (the daily limit counts these); null when written without sign-in.</summary>
    public Guid? UserId { get; set; }
    public string Json { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>A deck the user changed and kept: its full list (JSON of name and copies), one per theme unit.</summary>
public class SavedDeck
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string UnitId { get; set; } = "";
    public string? Format { get; set; }
    public string CardsJson { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// A deck the user builds card by card, from nothing: its name, the colors picked on top of the cards' own, the chosen cards
/// (JSON of name and copies; the engine adds the mana base) and the pinned cards suggestions never cut (JSON list of names).
/// </summary>
public class CustomDeck
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string Name { get; set; } = "";
    public string Colors { get; set; } = "";
    /// <summary>The format the deck is built for ("standard", "modern", …); empty for no legality limit.</summary>
    public string Format { get; set; } = "";
    public string CardsJson { get; set; } = "[]";
    public string PinnedJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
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
