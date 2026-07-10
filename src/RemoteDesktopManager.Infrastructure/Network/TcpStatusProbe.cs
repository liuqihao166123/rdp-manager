using System.Diagnostics;
using System.Net.Sockets;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Infrastructure.Network;

public sealed class TcpStatusProbe(TimeSpan? timeout = null) : IStatusProbe
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(3);

    public async Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.StartNew();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_timeout);
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, timeoutCts.Token);
            started.Stop();
            return new StatusSnapshot(OnlineStatus.Online, DateTimeOffset.Now, "RDP 端口可连接", started.Elapsed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new StatusSnapshot(OnlineStatus.Offline, DateTimeOffset.Now, $"连接超时（{_timeout.TotalSeconds:0.#} 秒）");
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.ConnectionRefused or SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable)
        {
            return new StatusSnapshot(OnlineStatus.Offline, DateTimeOffset.Now, Describe(ex.SocketErrorCode));
        }
        catch (SocketException ex)
        {
            return new StatusSnapshot(OnlineStatus.Error, DateTimeOffset.Now, Describe(ex.SocketErrorCode));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new StatusSnapshot(OnlineStatus.Error, DateTimeOffset.Now, ex.Message);
        }
    }

    private static string Describe(SocketError error) => error switch
    {
        SocketError.ConnectionRefused => "目标拒绝了连接",
        SocketError.HostNotFound or SocketError.NoData => "无法解析主机地址",
        SocketError.HostUnreachable => "主机不可达",
        SocketError.NetworkUnreachable => "网络不可达",
        SocketError.TimedOut => "连接超时",
        _ => $"网络错误：{error}"
    };
}
