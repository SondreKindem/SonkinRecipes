using System.Net;
using System.Net.Sockets;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Tests;

public sealed class ConnectionsTests
{
    // These addresses are set aside for documentation, so nothing answers there.
    static readonly IPAddress[] Silent = [IPAddress.Parse("192.0.2.1"), IPAddress.Parse("198.51.100.1"), IPAddress.Parse("203.0.113.1")];

    [Fact]
    public async Task Addresses_that_do_not_answer_hardly_delay_the_one_that_does()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = await Connections.Open([.. Silent, IPAddress.Loopback], ((IPEndPoint)listener.LocalEndpoint).Port, patience.Token);
        using var other = await listener.AcceptTcpClientAsync(patience.Token);
        await stream.WriteAsync(new byte[] { 42 }, patience.Token);
        Assert.Equal(42, other.GetStream().ReadByte());
    }

    [Fact]
    public async Task It_fails_when_every_address_refuses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await Assert.ThrowsAsync<SocketException>(() => Connections.Open([IPAddress.Loopback, IPAddress.Loopback], port, CancellationToken.None));
    }
}
