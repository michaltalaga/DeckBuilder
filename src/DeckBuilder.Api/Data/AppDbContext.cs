using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DeckBuilder.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<CollectionCard> CollectionCards => Set<CollectionCard>();

    public DbSet<AiAnswer> AiAnswers => Set<AiAnswer>();

    public DbSet<SavedDeck> SavedDecks => Set<SavedDeck>();

    public DbSet<CustomDeck> CustomDecks => Set<CustomDeck>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite keeps no time zone. Every DateTime is written as UTC, so read it back as UTC: the API then always sends "…Z".
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Collection>(collection =>
        {
            collection.HasKey(c => c.Id);
            collection.Property(c => c.Name).HasMaxLength(100).IsRequired();
            collection.Property(c => c.Kind).HasMaxLength(20).IsRequired();
            collection.HasIndex(c => c.UserId);
            collection.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            collection.HasMany(c => c.Cards).WithOne(k => k.Collection).HasForeignKey(k => k.CollectionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CollectionCard>(card =>
        {
            card.HasKey(k => k.Id);
            card.Property(k => k.Name).HasMaxLength(200).IsRequired();
            card.Property(k => k.PrintingId).HasMaxLength(36);
            card.HasIndex(k => new { k.CollectionId, k.Name }).IsUnique();
        });

        modelBuilder.Entity<AiAnswer>(answer =>
        {
            answer.HasKey(a => a.Key);
            answer.Property(a => a.Key).HasMaxLength(64);
            answer.Property(a => a.Kind).HasMaxLength(20).IsRequired();
            answer.Property(a => a.Json).IsRequired();
            answer.HasIndex(a => new { a.UserId, a.CreatedAt });
        });

        modelBuilder.Entity<SavedDeck>(deck =>
        {
            deck.HasKey(d => d.Id);
            deck.Property(d => d.UnitId).HasMaxLength(100).IsRequired();
            deck.Property(d => d.Format).HasMaxLength(20);
            deck.Property(d => d.CardsJson).IsRequired();
            deck.HasIndex(d => new { d.UserId, d.UnitId }).IsUnique();
            deck.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CustomDeck>(deck =>
        {
            deck.HasKey(d => d.Id);
            deck.Property(d => d.Name).HasMaxLength(100).IsRequired();
            deck.Property(d => d.Colors).HasMaxLength(5).IsRequired();
            deck.Property(d => d.Format).HasMaxLength(20).IsRequired();
            deck.Property(d => d.CardsJson).IsRequired();
            deck.Property(d => d.PinnedJson).IsRequired();
            deck.HasIndex(d => d.UserId);
            deck.HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>(user =>
        {
            user.HasKey(u => u.Id);
            user.Property(u => u.Email).HasMaxLength(320).IsRequired();
            user.Property(u => u.DisplayName).HasMaxLength(200).IsRequired();
            user.Property(u => u.AvatarUrl).HasMaxLength(2048);
            user.HasIndex(u => u.Email);
            user.HasMany(u => u.Logins).WithOne(l => l.User).HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ExternalLogin>(login =>
        {
            login.HasKey(l => l.Id);
            login.Property(l => l.Provider).HasMaxLength(50).IsRequired();
            login.Property(l => l.ProviderKey).HasMaxLength(200).IsRequired();
            login.HasIndex(l => new { l.Provider, l.ProviderKey }).IsUnique();
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public static class SqliteStorage
{
    /// <summary>SQLite creates the database file but not its folder.</summary>
    public static void EnsureDirectory(string connectionString)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrEmpty(dataSource) || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)) return;
        var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    }
}
