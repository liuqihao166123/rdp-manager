using System.IO;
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

    private sealed class ThrowingStore : IProfileStore
    {
        public string? LastRecoveryNotice => null;
        public Task<AppData> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(new AppData());
        public Task SaveAsync(AppData data, CancellationToken cancellationToken = default) =>
            throw new IOException("save failed");
    }

    private sealed class FixedProbe(OnlineStatus status) : IStatusProbe
    {
        public Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new StatusSnapshot(status, DateTimeOffset.Now, "test"));
    }

    private sealed class NoopLauncher : IRdpConnectionLauncher
    {
        public Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CleanupOrphanedCredentialsAsync() => Task.CompletedTask;
    }

    private sealed class ThrowOnceUpdateService : IUpdateService
    {
        public int Calls { get; private set; }

        public Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls == 1) throw new InvalidOperationException("unexpected");
            return Task.FromResult(UpdateCheckResult.Current());
        }
    }

    private static MainViewModel CreateViewModel(
        AppData data,
        OnlineStatus probeStatus = OnlineStatus.Online,
        FakeUpdateService? updates = null) =>
        new(new FakeStore { Data = data }, new FixedProbe(probeStatus), new FakeCredentialService(),
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), updates ?? new FakeUpdateService());

    private static UpdateInfo Update(string version) => new(
        Version.Parse(version),
        $"版本 {version}",
        "更新说明",
        DateTimeOffset.Parse("2026-07-29T00:00:00Z"),
        new Uri("https://example.com/releases/latest"));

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

    [Fact]
    public async Task SelectedEmptyGroup_ReportsFilteredEmptyState()
    {
        var emptyGroup = new RemoteGroup { Name = "空分组" };
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Groups = [emptyGroup],
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();

        vm.SelectedGroup = vm.GroupFilters.Single(g => g.Id == emptyGroup.Id);

        Assert.Equal(1, vm.TotalCount);
        Assert.Equal(0, vm.FilteredCount);
        Assert.False(vm.HasNoProfiles);
        Assert.True(vm.HasNoFilteredProfiles);
    }

    [Fact]
    public async Task RebuildRows_AfterSave_PreservesSelectedGroup()
    {
        var group = new RemoteGroup { Name = "生产" };
        var existing = new RemoteProfile { Name = "A", Host = "a", GroupId = group.Id };
        var data = new AppData { AutoRefreshSeconds = 0, Groups = [group], Profiles = [existing] };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();
        vm.SelectedGroup = vm.GroupFilters.Single(g => g.Id == group.Id);

        await vm.SaveProfileAsync(new RemoteProfile { Name = "B", Host = "b" }, null);

        Assert.Equal(group.Id, vm.SelectedGroup?.Id);
    }

    [Fact]
    public async Task SetThemeAsync_PersistsTheme()
    {
        var store = new FakeStore { Data = new AppData { AutoRefreshSeconds = 0 } };
        var vm = new MainViewModel(store, new FixedProbe(OnlineStatus.Online), new FakeCredentialService(),
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), new FakeUpdateService());
        await vm.InitializeAsync();

        await vm.SetThemeAsync("Dark");

        Assert.Equal("Dark", store.Data.Theme);
        Assert.Equal("主题：深色", vm.ThemeLabel);
    }

    [Fact]
    public async Task DeleteProfilesAsync_DeletesEverySelectedProfileAndClearsCredentials()
    {
        var profiles = new[]
        {
            new RemoteProfile { Name = "A", Host = "a" },
            new RemoteProfile { Name = "B", Host = "b" },
            new RemoteProfile { Name = "C", Host = "c" }
        };
        var store = new FakeStore { Data = new AppData { AutoRefreshSeconds = 0, Profiles = [.. profiles] } };
        var credentials = new FakeCredentialService();
        var vm = new MainViewModel(store, new FixedProbe(OnlineStatus.Online), credentials,
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), new FakeUpdateService());
        await vm.InitializeAsync();

        await vm.DeleteProfilesAsync(vm.Rows.Take(2).ToList());

        Assert.Single(store.Data.Profiles);
        Assert.Equal(profiles[2].Id, store.Data.Profiles[0].Id);
        Assert.Equal(2, credentials.Clears.Count);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AutomaticAvailable_ReturnsUpdateAndSetsState()
    {
        var update = Update("2.0.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData(), updates: updates);

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Same(update, result);
        Assert.True(vm.HasAvailableUpdate);
        Assert.Same(update, vm.AvailableUpdate);
        Assert.Contains(update.VersionText, vm.UpdateLabel);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AutomaticIgnored_ReturnsNullButKeepsAvailableState()
    {
        var update = Update("2.0.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData { IgnoredUpdateVersion = update.VersionText }, updates: updates);
        await vm.InitializeAsync();

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Null(result);
        Assert.True(vm.HasAvailableUpdate);
        Assert.Same(update, vm.AvailableUpdate);
        Assert.Contains(update.VersionText, vm.UpdateLabel);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ManualIgnored_ReturnsUpdate()
    {
        var update = Update("2.0.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData { IgnoredUpdateVersion = update.VersionText }, updates: updates);
        await vm.InitializeAsync();

        var result = await vm.CheckForUpdatesAsync(manual: true);

        Assert.Same(update, result);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AutomaticFailure_DoesNotChangeNotice()
    {
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Failure("网络不可用") };
        var vm = CreateViewModel(new AppData(), updates: updates);
        vm.Notice = "原提示";

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Null(result);
        Assert.Equal("原提示", vm.Notice);
        Assert.Equal("检测更新", vm.UpdateLabel);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ManualFailure_ShowsFriendlyNotice()
    {
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Failure("网络不可用") };
        var vm = CreateViewModel(new AppData(), updates: updates);

        var result = await vm.CheckForUpdatesAsync(manual: true);

        Assert.Null(result);
        Assert.Contains("网络不可用", vm.Notice);
        Assert.Contains("更新", vm.Notice);
        Assert.Equal("检测更新", vm.UpdateLabel);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ManualCurrent_ShowsVersionAndTemporaryLabel()
    {
        var vm = CreateViewModel(new AppData());

        var result = await vm.CheckForUpdatesAsync(manual: true);

        Assert.Null(result);
        Assert.Equal("当前已是最新版", vm.UpdateLabel);
        Assert.Contains(vm.CurrentVersionText, vm.Notice);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ConcurrentCallReturnsImmediatelyAndOnlyCallsServiceOnce()
    {
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new FakeUpdateService { Gate = gate };
        var vm = CreateViewModel(new AppData(), updates: updates);

        var first = vm.CheckForUpdatesAsync(manual: true);
        var second = vm.CheckForUpdatesAsync(manual: true);
        var completed = await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(1)));

        Assert.Same(second, completed);
        Assert.Null(await second);
        Assert.Equal(1, updates.Calls);
        Assert.True(vm.IsCheckingForUpdates);

        gate.SetResult(null);
        await first;
        Assert.False(vm.IsCheckingForUpdates);
    }

    [Fact]
    public async Task CancelBackgroundWork_CancelsPendingUpdateCheckAndResetsState()
    {
        var updates = new FakeUpdateService
        {
            Gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        var vm = CreateViewModel(new AppData(), updates: updates);
        var pending = vm.CheckForUpdatesAsync(manual: true);

        vm.CancelBackgroundWork();
        var result = await pending;

        Assert.Null(result);
        Assert.True(updates.LastToken.IsCancellationRequested);
        Assert.False(vm.IsCheckingForUpdates);
        Assert.True(vm.CanCheckForUpdates);
    }

    [Fact]
    public async Task IgnoreUpdateAsync_PersistsExactVersionAndExplainsFutureReminder()
    {
        var store = new FakeStore { Data = new AppData() };
        var vm = new MainViewModel(store, new FixedProbe(OnlineStatus.Online), new FakeCredentialService(),
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), new FakeUpdateService());
        var update = Update("2.0.0");

        await vm.IgnoreUpdateAsync(update);

        Assert.Equal(update.VersionText, store.Data.IgnoredUpdateVersion);
        Assert.Contains(update.VersionText, vm.Notice);
        Assert.Contains("更高版本", vm.Notice);
    }

    [Fact]
    public async Task IgnoreUpdateAsync_SaveFailurePropagatesToCaller()
    {
        var vm = new MainViewModel(new ThrowingStore(), new FixedProbe(OnlineStatus.Online),
            new FakeCredentialService(), new NoopLauncher(), new DataExchangeService(new RdpFileCodec()),
            new FakeUpdateService());
        var update = Update("2.0.0");

        var exception = await Assert.ThrowsAsync<IOException>(() => vm.IgnoreUpdateAsync(update));

        Assert.Equal("save failed", exception.Message);
        Assert.Equal(update.VersionText, vm.Data.IgnoredUpdateVersion);
        Assert.DoesNotContain("已忽略版本", vm.Notice);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_OldIgnoredVersionDoesNotBlockHigherVersion()
    {
        var update = Update("2.1.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData { IgnoredUpdateVersion = "2.0.0" }, updates: updates);
        await vm.InitializeAsync();

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Same(update, result);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_CurrentAfterAvailableClearsAvailableState()
    {
        var update = Update("2.0.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData(), updates: updates);
        await vm.CheckForUpdatesAsync(manual: false);
        updates.Result = UpdateCheckResult.Current();

        await vm.CheckForUpdatesAsync(manual: false);

        Assert.False(vm.HasAvailableUpdate);
        Assert.Null(vm.AvailableUpdate);
        Assert.Equal("检测更新", vm.UpdateLabel);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_UnexpectedExceptionPropagatesAndReleasesGate()
    {
        var updates = new ThrowOnceUpdateService();
        var vm = new MainViewModel(new FakeStore(), new FixedProbe(OnlineStatus.Online), new FakeCredentialService(),
            new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), updates);

        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.CheckForUpdatesAsync(manual: true));
        var second = await vm.CheckForUpdatesAsync(manual: true);

        Assert.Null(second);
        Assert.Equal(2, updates.Calls);
        Assert.False(vm.IsCheckingForUpdates);
        Assert.True(vm.CanCheckForUpdates);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AfterCancellationCanCheckAgain()
    {
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new FakeUpdateService { Gate = gate };
        var vm = CreateViewModel(new AppData(), updates: updates);
        var pending = vm.CheckForUpdatesAsync(manual: false);
        vm.CancelBackgroundWork();
        await pending;
        updates.Gate = null;

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Null(result);
        Assert.Equal(2, updates.Calls);
        Assert.False(vm.IsCheckingForUpdates);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_PendingCheckShowsCheckingState()
    {
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new FakeUpdateService { Gate = gate };
        var vm = CreateViewModel(new AppData(), updates: updates);

        var pending = vm.CheckForUpdatesAsync(manual: true);
        await WaitForCallsAsync(updates, 1);

        Assert.True(vm.IsCheckingForUpdates);
        Assert.False(vm.CanCheckForUpdates);
        Assert.Equal("正在检测更新…", vm.UpdateLabel);

        gate.SetResult(null);
        await pending;
    }

    [Fact]
    public async Task CheckForUpdatesAsync_AutomaticFailureAfterAvailablePreservesAvailableStateAndNotice()
    {
        var update = Update("2.0.0");
        var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(update) };
        var vm = CreateViewModel(new AppData(), updates: updates);
        await vm.CheckForUpdatesAsync(manual: false);
        vm.Notice = "原提示";
        updates.Result = UpdateCheckResult.Failure("网络不可用");

        var result = await vm.CheckForUpdatesAsync(manual: false);

        Assert.Null(result);
        Assert.True(vm.HasAvailableUpdate);
        Assert.Same(update, vm.AvailableUpdate);
        Assert.Equal($"发现新版本 {update.VersionText}", vm.UpdateLabel);
        Assert.Equal("原提示", vm.Notice);
    }

    [Fact]
    public async Task CancelBackgroundWork_WhenServiceIgnoresCancellation_DoesNotProcessReturnedCurrent()
    {
        var gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = new FakeUpdateService
        {
            Gate = gate,
            IgnoreCancellation = true,
            Result = UpdateCheckResult.Current()
        };
        var vm = CreateViewModel(new AppData(), updates: updates);
        vm.Notice = "原提示";
        var pending = vm.CheckForUpdatesAsync(manual: true);
        await WaitForCallsAsync(updates, 1);

        vm.CancelBackgroundWork();
        gate.SetResult(null);
        var result = await pending;

        Assert.Null(result);
        Assert.False(vm.IsCheckingForUpdates);
        Assert.Equal("检测更新", vm.UpdateLabel);
        Assert.Equal("原提示", vm.Notice);
    }

    private static async Task WaitForCallsAsync(FakeUpdateService updates, int expected)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        while (updates.Calls < expected && DateTime.UtcNow < deadline)
            await Task.Yield();
        Assert.Equal(expected, updates.Calls);
    }

    [Fact]
    public void CurrentVersionText_IsNonEmptyAndSafeToRead()
    {
        var vm = CreateViewModel(new AppData());

        Assert.NotNull(vm.CurrentVersion);
        Assert.Equal(4, vm.CurrentVersion.ToString().Split('.').Length);
        Assert.False(string.IsNullOrWhiteSpace(vm.CurrentVersionText));
    }
}
