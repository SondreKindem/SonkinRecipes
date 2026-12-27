using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Auth;

public sealed class UserStore(AppDb db, TimeProvider time)
{
    static readonly PasswordHasher<UserRow> Hasher = new();
    static readonly string UnusedHash = Hasher.HashPassword(null!, Guid.NewGuid().ToString());

    public Task<bool> Any(CancellationToken cancel) => db.Users.AnyAsync(cancel);

    public Task<UserRow?> Find(string id, CancellationToken cancel) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancel);

    public async Task<UserRow> AddLocalAdmin(string userName, string password, CancellationToken cancel)
    {
        var user = NewUser(userName.Trim());
        user.UserName = Key(userName);
        user.IsAdmin = true;
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancel);
        return user;
    }

    public async Task<UserRow?> CheckPassword(string userName, string password, CancellationToken cancel)
    {
        var key = Key(userName);
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserName == key, cancel);
        // Check something either way, so the time taken does not reveal which names exist.
        var result = Hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? UnusedHash, password);
        if (user?.PasswordHash is null || result == PasswordVerificationResult.Failed) return null;

        if (result == PasswordVerificationResult.SuccessRehashNeeded) user.PasswordHash = Hasher.HashPassword(user, password);
        user.LastSignInAt = Now();
        await db.SaveChangesAsync(cancel);
        return user;
    }

    /// <summary>
    /// Finds or creates the account for someone the login provider has vouched for.
    /// Accounts are matched on the provider's own id and never on e-mail, which could be used to take one over.
    /// </summary>
    public async Task<UserRow> SignInFromProvider(string issuer, string subject, string name, bool? isAdmin, CancellationToken cancel)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Issuer == issuer && u.Subject == subject, cancel);
        if (user is null)
        {
            user = NewUser(name);
            user.Issuer = issuer;
            user.Subject = subject;
            db.Users.Add(user);
        }
        user.Name = name;
        user.IsAdmin = isAdmin ?? user.IsAdmin;
        user.LastSignInAt = Now();
        await db.SaveChangesAsync(cancel);
        return user;
    }

    UserRow NewUser(string name) =>
        new() { Id = Guid.CreateVersion7().ToString("n"), Name = name, CreatedAt = Now(), LastSignInAt = Now() };

    DateTime Now() => time.GetUtcNow().UtcDateTime;

    static string Key(string userName) => userName.Trim().ToLowerInvariant();
}
