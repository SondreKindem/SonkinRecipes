using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Import;

/// <summary>Keeps the picture reading settings in the database, with the key of the AI service encrypted.</summary>
public sealed class ReadingSettingsStore(IDbContextFactory<AppDb> databases, IDataProtectionProvider protection, ILogger<ReadingSettingsStore> logger)
{
    const string Key = "reading";
    readonly IDataProtector _protector = protection.CreateProtector("SonkinRecipes.ReadingSettings");
    volatile ReadingSettings? _current;

    /// <summary>The settings including the key. Never send this object to a client.</summary>
    public ReadingSettings Current => _current ??= Load();

    public async Task Save(ReadingSettings settings, CancellationToken cancel)
    {
        var stored = settings with { AiKey = settings.AiKey is null ? null : _protector.Protect(settings.AiKey), HasAiKey = false };
        var json = JsonSerializer.Serialize(stored, RecipeJson.Options);
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await db.Settings.FindAsync([Key], cancel) is { } row) row.Value = json;
        else db.Settings.Add(new SettingRow { Key = Key, Value = json });
        await db.SaveChangesAsync(cancel);
        _current = settings;
    }

    ReadingSettings Load()
    {
        using var db = databases.CreateDbContext();
        if (db.Settings.Find(Key) is not { } row) return new();
        var settings = JsonSerializer.Deserialize<ReadingSettings>(row.Value, RecipeJson.Options)!;
        if (settings.AiKey is { } key)
        {
            try
            {
                settings.AiKey = _protector.Unprotect(key);
            }
            catch (CryptographicException)
            {
                logger.LogError("The AI service's key cannot be read, because the files in the keys folder have changed. Enter it again in settings.");
                settings.AiKey = null;
            }
        }
        return settings;
    }
}
