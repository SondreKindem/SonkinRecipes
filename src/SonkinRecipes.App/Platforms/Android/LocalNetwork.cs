using System.Net;
using System.Net.Sockets;

namespace SonkinRecipes.App;

/// <summary>From Android 17 an app must ask before it can reach a server in the same home.</summary>
public static class LocalNetwork
{
    /// <summary>Asks if this address needs it. Without an answer or with a no, connecting fails like any other dead address.</summary>
    public static async Task AskFor(Uri server)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(37) && await IsLocal(server.DnsSafeHost)
            && await Permissions.CheckStatusAsync<Permission>() != PermissionStatus.Granted)
            await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permission>);
    }

    static async Task<bool> IsLocal(string host)
    {
        if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            return (await Dns.GetHostAddressesAsync(host)).Any(IsLocal);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6) return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        return address.GetAddressBytes() switch
        {
            [10, ..] or [192, 168, ..] or [169, 254, ..] => true,
            [172, var second, ..] => second is >= 16 and < 32,
            // Tailscale and other private networks.
            [100, var second, ..] => second is >= 64 and < 128,
            _ => false,
        };
    }

    sealed class Permission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions => [("android.permission.ACCESS_LOCAL_NETWORK", true)];
    }
}
