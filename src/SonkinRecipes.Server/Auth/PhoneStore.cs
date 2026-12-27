using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Auth;

public sealed class PhoneStore(AppDb db, TimeProvider time)
{
    /// <summary>A phone that has not been used for this long has to sign in again.</summary>
    static readonly TimeSpan Unused = TimeSpan.FromDays(90);

    /// <summary>Returns the token, which is not kept here and cannot be shown again.</summary>
    public async Task<string> Add(string userId, string name, bool fromProvider, CancellationToken cancel)
    {
        var token = Secrets.New();
        var now = Now();
        db.Phones.Add(new()
        {
            Id = Guid.CreateVersion7().ToString("n"), UserId = userId, Name = name, TokenHash = Secrets.Hash(token),
            FromProvider = fromProvider, CreatedAt = now, LastUsedAt = now,
        });
        await db.SaveChangesAsync(cancel);
        return token;
    }

    public async Task<PhoneRow?> Find(string token, CancellationToken cancel)
    {
        var hash = Secrets.Hash(token);
        var now = Now();
        var oldest = now - Unused;
        var phone = await db.Phones.AsNoTracking().FirstOrDefaultAsync(p => p.TokenHash == hash && p.LastUsedAt > oldest, cancel);
        // Once an hour is exact enough, and saves a write for every picture on a page.
        if (phone is not null && now - phone.LastUsedAt > TimeSpan.FromHours(1))
            await db.Phones.Where(p => p.Id == phone.Id).ExecuteUpdateAsync(p => p.SetProperty(x => x.LastUsedAt, now), cancel);
        return phone;
    }

    public Task<List<PhoneRow>> List(string userId, CancellationToken cancel)
    {
        var oldest = Now() - Unused;
        return db.Phones.AsNoTracking().Where(p => p.UserId == userId && p.LastUsedAt > oldest).OrderByDescending(p => p.LastUsedAt).ToListAsync(cancel);
    }

    public async Task<bool> Remove(string userId, string id, CancellationToken cancel) =>
        await db.Phones.Where(p => p.UserId == userId && p.Id == id).ExecuteDeleteAsync(cancel) > 0;

    DateTime Now() => time.GetUtcNow().UtcDateTime;
}

/// <summary>
/// Codes that bring a sign-in from the phone's browser to the app. Each works once and for a few minutes,
/// and only for the app that asked for it (this is the PKCE scheme from RFC 7636).
/// </summary>
public sealed class PhoneCodes(TimeProvider time)
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(3);
    readonly Dictionary<string, Waiting> _waiting = [];
    readonly Lock _lock = new();

    public sealed record Waiting(string UserId, string PhoneName, bool FromProvider, string Challenge, DateTimeOffset Until);

    public static bool IsChallenge(string? value) => value is { Length: 43 } && Base64Url.IsValid(value);

    public string Add(string userId, string phoneName, bool fromProvider, string challenge)
    {
        var code = Secrets.New();
        var now = time.GetUtcNow();
        lock (_lock)
        {
            foreach (var old in _waiting.Where(w => w.Value.Until < now).Select(w => w.Key).ToList()) _waiting.Remove(old);
            _waiting[Secrets.Hash(code)] = new(userId, phoneName, fromProvider, challenge, now + Lifetime);
        }
        return code;
    }

    public Waiting? Take(string? code, string? verifier)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(verifier)) return null;
        lock (_lock)
        {
            return _waiting.Remove(Secrets.Hash(code), out var waiting) && waiting.Until >= time.GetUtcNow()
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Secrets.Hash(verifier)), Encoding.ASCII.GetBytes(waiting.Challenge)) ? waiting : null;
        }
    }
}

static class Secrets
{
    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>These secrets are long and random, so unlike passwords they need no slow hash.</summary>
    public static string Hash(string secret) => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
