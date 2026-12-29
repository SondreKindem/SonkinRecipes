using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Data;

/// <summary>Keeps what the website is called in the database.</summary>
public sealed class SiteSettingsStore(IDbContextFactory<AppDb> databases)
{
    const string Key = "site";
    volatile SiteSettings? _current;

    public string Name => (_current ??= Load()).Name ?? SiteSettings.DefaultName;

    public async Task Save(SiteSettings settings, CancellationToken cancel)
    {
        var json = JsonSerializer.Serialize(settings, RecipeJson.Options);
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await db.Settings.FindAsync([Key], cancel) is { } row) row.Value = json;
        else db.Settings.Add(new SettingRow { Key = Key, Value = json });
        await db.SaveChangesAsync(cancel);
        _current = settings;
    }

    SiteSettings Load()
    {
        using var db = databases.CreateDbContext();
        return db.Settings.Find(Key) is { } row ? JsonSerializer.Deserialize<SiteSettings>(row.Value, RecipeJson.Options)! : new(null);
    }
}
