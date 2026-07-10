using System.Net;
using System.Net.Sockets;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Infrastructure.Network;

namespace RemoteDesktopManager.Tests;

public sealed class TcpStatusProbeTests
{
    [Fact]
    public async Task Probe_ReturnsOnlineForListeningPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var result = await new TcpStatusProbe(TimeSpan.FromSeconds(1)).ProbeAsync("127.0.0.1", port);
            Assert.Equal(OnlineStatus.Online, result.Status);
            Assert.NotNull(result.Latency);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Probe_ReturnsOfflineForRefusedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var result = await new TcpStatusProbe(TimeSpan.FromSeconds(1)).ProbeAsync("127.0.0.1", port);
        Assert.Equal(OnlineStatus.Offline, result.Status);
    }
}
