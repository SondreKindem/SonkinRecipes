using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Auth;

/// <summary>Keeps the sign-in settings in the database, with the client secret encrypted.</summary>
public sealed class SignInSettingsStore(
    IDbContextFactory<AppDb> databases,
    IDataProtectionProvider protection,
    IOptionsMonitorCache<OpenIdConnectOptions> providerOptions,
    IConfiguration configuration,
    ILogger<SignInSettingsStore> logger)
{
    const string Key = "sign-in";
    readonly IDataProtector _protector = protection.CreateProtector("SonkinRecipes.SignInSettings");
    volatile SignInSettings? _current;

    /// <summary>The settings including the secret. Never send this object to a client.</summary>
    public SignInSettings Current => _current ??= Load();

    public bool HasProvider => Current is { Authority: not null, ClientId: not null };

    /// <summary>
    /// Passwords stay available without a provider, and can be forced back on from the server's
    /// configuration when the provider is broken and nobody can get in.
    /// </summary>
    public bool PasswordSignIn => Current.PasswordSignIn || !HasProvider || configuration.GetValue<bool>("ForcePasswordSignIn");

    public async Task Save(SignInSettings settings, CancellationToken cancel)
    {
        var stored = settings with
        {
            ClientSecret = settings.ClientSecret is null ? null : _protector.Protect(settings.ClientSecret),
            HasClientSecret = false,
        };
        var json = JsonSerializer.Serialize(stored, RecipeJson.Options);
        await using var db = await databases.CreateDbContextAsync(cancel);
        if (await db.Settings.FindAsync([Key], cancel) is { } row) row.Value = json;
        else db.Settings.Add(new SettingRow { Key = Key, Value = json });
        await db.SaveChangesAsync(cancel);

        _current = settings;
        // Makes the next sign-in read the new provider details.
        providerOptions.TryRemove(OpenIdConnectDefaults.AuthenticationScheme);
    }

    SignInSettings Load()
    {
        using var db = databases.CreateDbContext();
        if (db.Settings.Find(Key) is not { } row) return new SignInSettings();
        var settings = JsonSerializer.Deserialize<SignInSettings>(row.Value, RecipeJson.Options)!;
        if (settings.ClientSecret is { } secret)
        {
            try
            {
                settings.ClientSecret = _protector.Unprotect(secret);
            }
            catch (CryptographicException)
            {
                logger.LogError("The login provider's client secret cannot be read, because the files in the keys folder have changed. Enter it again in settings.");
                settings.ClientSecret = null;
            }
        }
        return settings;
    }
}
