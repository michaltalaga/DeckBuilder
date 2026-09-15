using DeckBuilder.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DeckBuilder.Api.Auth;

/// <summary>Creates or updates accounts from external sign-ins.</summary>
public sealed class UserService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _time;

    public UserService(AppDbContext db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Finds the account behind (provider, providerKey) or creates one; refreshes profile data and the login timestamp.</summary>
    public async Task<User> UpsertExternalLoginAsync(string provider, string providerKey, string? email, string? displayName, string? avatarUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(provider)) throw new ArgumentException("provider is required", nameof(provider));
        if (string.IsNullOrWhiteSpace(providerKey)) throw new ArgumentException("providerKey is required", nameof(providerKey));

        var now = _time.GetUtcNow().UtcDateTime;
        var login = await _db.ExternalLogins.Include(l => l.User)
            .SingleOrDefaultAsync(l => l.Provider == provider && l.ProviderKey == providerKey, ct);

        User user;
        if (login is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                Email = email ?? "",
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? (email ?? provider) : displayName,
                AvatarUrl = avatarUrl,
                CreatedAt = now,
                LastLoginAt = now,
            };
            user.Logins.Add(new ExternalLogin { Provider = provider, ProviderKey = providerKey, CreatedAt = now });
            _db.Users.Add(user);
        }
        else
        {
            user = login.User;
            if (!string.IsNullOrWhiteSpace(email)) user.Email = email;
            if (!string.IsNullOrWhiteSpace(displayName)) user.DisplayName = displayName;
            if (!string.IsNullOrWhiteSpace(avatarUrl)) user.AvatarUrl = avatarUrl;
            user.LastLoginAt = now;
        }
        await _db.SaveChangesAsync(ct);
        return user;
    }

    public Task<User?> FindAsync(Guid id, CancellationToken ct = default)
        => _db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
}
