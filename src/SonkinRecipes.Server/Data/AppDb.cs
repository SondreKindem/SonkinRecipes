using Microsoft.EntityFrameworkCore;

namespace SonkinRecipes.Server.Data;

public sealed class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<RecipeRow> Recipes => Set<RecipeRow>();
    public DbSet<StarRow> Stars => Set<StarRow>();
    public DbSet<MenuRow> Menus => Set<MenuRow>();
    public DbSet<WeekRow> Weeks => Set<WeekRow>();
    public DbSet<WeekShareRow> WeekShares => Set<WeekShareRow>();
    public DbSet<ShoppingListRow> ShoppingLists => Set<ShoppingListRow>();
    public DbSet<ImportRow> Imports => Set<ImportRow>();
    public DbSet<UserRow> Users => Set<UserRow>();
    public DbSet<PhoneRow> Phones => Set<PhoneRow>();
    public DbSet<SettingRow> Settings => Set<SettingRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<RecipeRow>(e =>
        {
            e.HasIndex(r => r.UpdatedAt);
            // Two people saving the same recipe at once must not silently overwrite each other.
            e.Property(r => r.UpdatedAt).IsConcurrencyToken();
        });
        model.Entity<StarRow>(e =>
        {
            e.HasKey(s => new { s.UserId, s.RecipeId });
            e.HasOne<UserRow>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<RecipeRow>().WithMany().HasForeignKey(s => s.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<UserRow>(e =>
        {
            e.HasIndex(u => u.UserName).IsUnique();
            e.HasIndex(u => new { u.Issuer, u.Subject }).IsUnique();
        });
        model.Entity<PhoneRow>(e =>
        {
            e.HasIndex(p => p.TokenHash).IsUnique();
            e.HasOne<UserRow>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<WeekRow>(e =>
        {
            e.HasKey(w => new { w.OwnerId, w.Id });
            e.HasOne<UserRow>().WithMany().HasForeignKey(w => w.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<WeekShareRow>(e =>
        {
            e.HasKey(s => new { s.OwnerId, s.MemberId });
            e.HasOne<UserRow>().WithMany().HasForeignKey(s => s.OwnerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<UserRow>().WithMany().HasForeignKey(s => s.MemberId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ShoppingListRow>(e =>
        {
            e.HasKey(l => l.OwnerId);
            e.HasOne<UserRow>().WithMany().HasForeignKey(l => l.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<SettingRow>().HasKey(s => s.Key);
    }
}

/// <summary>
/// A recipe is stored whole as JSON, so the format can grow without changing the database.
/// The other columns are copies used to find and sort recipes.
/// </summary>
public sealed class RecipeRow
{
    public required string Id { get; set; }
    public required string Json { get; set; }

    /// <summary>Lower-case text of everything worth searching. SQLite itself only ignores case for a to z.</summary>
    public required string SearchText { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>A recipe that one person has starred. Recipes are shared, but stars are each person's own.</summary>
public sealed class StarRow
{
    public required string UserId { get; set; }
    public required string RecipeId { get; set; }
}

/// <summary>A menu, stored whole as JSON like recipes are.</summary>
public sealed class MenuRow
{
    public required string Id { get; set; }
    public required string Json { get; set; }
}

/// <summary>A week that one person has planned, stored whole as JSON. Its id holds the date of its first day, so each person can only have a week once.</summary>
public sealed class WeekRow
{
    public required string OwnerId { get; set; }
    public required string Id { get; set; }
    public required string Json { get; set; }
}

/// <summary>What one person has to buy, stored whole as JSON. Whoever can plan in their weeks can change it too.</summary>
public sealed class ShoppingListRow
{
    public required string OwnerId { get; set; }
    public required string Json { get; set; }
}

/// <summary>Someone who can see and change all the weeks and the shopping list of another person.</summary>
public sealed class WeekShareRow
{
    public required string OwnerId { get; set; }
    public required string MemberId { get; set; }
}

/// <summary>An import that nobody has saved as a recipe yet, stored whole as JSON like recipes are.</summary>
public sealed class ImportRow
{
    public required string Id { get; set; }
    public required string State { get; set; }
    public required string Json { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class UserRow
{
    public required string Id { get; set; }
    public required string Name { get; set; }

    /// <summary>Only the local admin has a user name and a password.</summary>
    public string? UserName { get; set; }
    public string? PasswordHash { get; set; }

    /// <summary>Who the person is at the login provider. The pair never changes, unlike a name or e-mail address.</summary>
    public string? Issuer { get; set; }
    public string? Subject { get; set; }
    public bool IsAdmin { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSignInAt { get; set; }
}

/// <summary>A phone where someone is signed in to the app. The token itself is only on the phone.</summary>
public sealed class PhoneRow
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }

    /// <summary>Whether the person came in through the login provider when the phone was connected.</summary>
    public bool FromProvider { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastUsedAt { get; set; }
}

public sealed class SettingRow
{
    public required string Key { get; set; }
    public required string Value { get; set; }
}
