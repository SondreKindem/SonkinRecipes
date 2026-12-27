using System.Security.Cryptography;
using System.Text;

namespace SonkinRecipes.Server.Auth;

/// <summary>
/// A one-time code printed in the server's log. It proves that whoever creates the first admin
/// runs the server, and is not just the first stranger to find it.
/// </summary>
public sealed class SetupCode(IConfiguration configuration)
{
    public string Value { get; } = configuration["SetupCode"] is { Length: > 0 } chosen
        ? chosen
        : RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12);

    /// <summary>Held while the first admin is created, so that only one can be.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public bool Matches(string? attempt) => CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes((attempt ?? "").Trim())), SHA256.HashData(Encoding.UTF8.GetBytes(Value)));
}
