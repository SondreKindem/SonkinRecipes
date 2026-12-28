using System.Net;
using System.Net.Sockets;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// Connects the way browsers do. A name often has several addresses, and some of them may not answer, such as the
/// IPv6 ones on a network where IPv6 does not work. .NET waits for each in turn, which can take many minutes.
/// </summary>
public static class Connections
{
    static readonly TimeSpan HeadStart = TimeSpan.FromMilliseconds(250);

    public static SocketsHttpHandler Handler(bool redirects = true) => new()
    {
        AllowAutoRedirect = redirects,
        ConnectTimeout = TimeSpan.FromSeconds(20),
        ConnectCallback = async (context, cancel) =>
            await Open(await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel), context.DnsEndPoint.Port, cancel),
    };

    /// <summary>Tries the addresses with a short head start for each, and keeps the first connection that is made.</summary>
    public static async Task<Stream> Open(IReadOnlyList<IPAddress> addresses, int port, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        List<Task<Socket>> tries = [];
        try
        {
            for (var next = 0; ;)
            {
                if (next < addresses.Count) tries.Add(Connect(addresses[next++], port, stop.Token));
                var first = Task.WhenAny(tries);
                if (next < addresses.Count && await Task.WhenAny(first, Task.Delay(HeadStart, cancel)) != first)
                {
                    cancel.ThrowIfCancellationRequested();
                    continue;
                }
                var done = await first;
                tries.Remove(done);
                if (done.IsCompletedSuccessfully || (tries.Count == 0 && next == addresses.Count)) return new NetworkStream(await done, ownsSocket: true);
            }
        }
        finally
        {
            await stop.CancelAsync();
            // One of the others may have connected at the same moment.
            foreach (var late in tries) _ = late.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        }
    }

    static async Task<Socket> Connect(IPAddress address, int port, CancellationToken cancel)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(address, port, cancel);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
