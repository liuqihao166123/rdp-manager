using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Infrastructure.Exchange;

namespace RemoteDesktopManager.Tests;

public sealed class MainViewModelTests
{
    private sealed class FakeStore : IProfileStore
    {
        public AppData Data = new();
        public string? LastRecoveryNotice => null;
        public Task<AppData> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Data);
        public Task SaveAsync(AppData data, CancellationToken cancellationToken = default) { Data = data; return Task.CompletedTask; }
    }

    private sealed class FixedProbe(OnlineStatus status) : IStatusProbe
    {
        public Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new StatusSnapshot(status, DateTimeOffset.Now, "test"));
    }

    private sealed class NoopLauncher : IRdpConnectionLauncher
    {
        public Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static MainViewModel CreateViewModel(AppData data, OnlineStatus probeStatus = OnlineStatus.Online) =>
        new(new FakeStore { Data = data }, new FixedProbe(probeStatus), new FakeCredentialService(),
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()));

    [Fact]
    public async Task FindConflict_MatchesSameHostPortUser_IgnoringCaseAndTrailingDot()
    {
        var existing = new RemoteProfile { Name = "生产", Host = "Server.LOCAL.", Port = 3389, Username = "Admin" };
        var vm = CreateViewModel(new AppData { Profiles = [existing] });
        await vm.ReplaceDataAsync(new AppData { Profiles = [existing] });

        var conflict = vm.FindConflict(new RemoteProfile { Host = "server.local", Port = 3389, Username = "admin" });
        Assert.NotNull(conflict);
        Assert.Equal(existing.Id, conflict!.Id);

        Assert.Null(vm.FindConflict(new RemoteProfile { Host = "server.local", Port = 3390, Username = "admin" }));
        Assert.Null(vm.FindConflict(new RemoteProfile { Host = "other.local", Port = 3389, Username = "admin" }));
    }

    [Fact]
    public async Task Initialize_ProbesEveryRow_AndTracksOnlineCount()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0, // 关闭后台计时，让测试确定性
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }, new RemoteProfile { Name = "B", Host = "b" }]
        };
        var vm = CreateViewModel(data, OnlineStatus.Online);

        await vm.InitializeAsync();

        Assert.Equal(2, vm.TotalCount);
        Assert.Equal(2, vm.OnlineCount);
        Assert.Equal(0, vm.OfflineCount);
    }

    [Fact]
    public async Task Initialize_CountsOfflineAndErrorAsUnavailable()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data, OnlineStatus.Offline);

        await vm.InitializeAsync();

        Assert.Equal(0, vm.OnlineCount);
        Assert.Equal(1, vm.OfflineCount);
    }
}
