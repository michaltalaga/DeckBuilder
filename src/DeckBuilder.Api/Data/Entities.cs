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
