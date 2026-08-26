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

    /// <summary>按 Host 返回不同状态的探测 Fake；字典可变，测试中可翻转某台主机的状态。</summary>
    private sealed class HostStatusProbe(Dictionary<string, OnlineStatus> map) : IStatusProbe
    {
        public Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
            => Task.FromResult(new StatusSnapshot(map[host], DateTimeOffset.Now, "test"));
    }

    /// <summary>第一次探测立即成功（Online），之后的调用挂起直到取消，用于覆盖探测中途被取消的路径。</summary>
    private sealed class SuccessThenHangProbe : IStatusProbe
    {
        private int _calls;

        public async Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
        {
            if (++_calls == 1)
                return new StatusSnapshot(OnlineStatus.Online, DateTimeOffset.Now, "first");
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new StatusSnapshot(OnlineStatus.Offline, DateTimeOffset.Now, "second");
        }
    }

    /// <summary>第一次探测立即返回 Online；第二次挂起直到取消（模拟被后到批次取消的先到批次）；第三次起立即返回 Online。</summary>
    private sealed class HangOnSecondProbe : IStatusProbe
    {
        private int _calls;

        public async Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default)
        {
            if (++_calls == 1)
                return new StatusSnapshot(OnlineStatus.Online, DateTimeOffset.Now, "init");
            if (_calls == 2)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new StatusSnapshot(OnlineStatus.Offline, DateTimeOffset.Now, "second");
            }
            return new StatusSnapshot(OnlineStatus.Online, DateTimeOffset.Now, "third");
        }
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
        FakeUpdateService? updates = null,
        IStatusProbe? probe = null) =>
        new(new FakeStore { Data = data }, probe ?? new FixedProbe(probeStatus), new FakeCredentialService(),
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
    public async Task StatusFilter_OnlineOnly_HidesOfflineAndErrorRows()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles =
            [
                new RemoteProfile { Name = "A", Host = "a" },
                new RemoteProfile { Name = "B", Host = "b" },
                new RemoteProfile { Name = "C", Host = "c" }
            ]
        };
        var map = new Dictionary<string, OnlineStatus>
        {
            ["a"] = OnlineStatus.Online,
            ["b"] = OnlineStatus.Offline,
            ["c"] = OnlineStatus.Error
        };
        var vm = CreateViewModel(data, probe: new HostStatusProbe(map));
        await vm.InitializeAsync();

        vm.ShowOnlineOnly = true;
        Assert.Equal(1, vm.FilteredCount);
        Assert.Equal("A", vm.ProfilesView.Cast<ProfileRowViewModel>().Single().Name);

        // Error 与 Offline 同归"离线"，与统计卡口径一致。
        vm.ShowOfflineOnly = true;
        Assert.Equal(2, vm.FilteredCount);

        vm.ShowAll = true;
        Assert.Equal(3, vm.FilteredCount);
    }

    [Fact]
    public async Task StatusFilter_SettingFalse_DoesNotChangeActiveFilter()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles =
            [
                new RemoteProfile { Name = "A", Host = "a" },
                new RemoteProfile { Name = "B", Host = "b" }
            ]
        };
        var map = new Dictionary<string, OnlineStatus> { ["a"] = OnlineStatus.Online, ["b"] = OnlineStatus.Offline };
        var vm = CreateViewModel(data, probe: new HostStatusProbe(map));
        await vm.InitializeAsync();

        vm.ShowOnlineOnly = true;
        // WPF RadioButton 取消选中会把绑定属性写回 false，只有显式 true 才应切换筛选。
        vm.ShowAll = false;
        vm.ShowOfflineOnly = false;
        Assert.Equal(1, vm.FilteredCount);
        Assert.True(vm.ShowOnlineOnly);
        Assert.False(vm.ShowAll);
        Assert.False(vm.ShowOfflineOnly);
    }

    [Fact]
    public async Task StatusFilter_RowBecomingOnline_AppearsInFilteredView()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles =
            [
                new RemoteProfile { Name = "A", Host = "a" },
                new RemoteProfile { Name = "B", Host = "b" }
            ]
        };
        var map = new Dictionary<string, OnlineStatus> { ["a"] = OnlineStatus.Online, ["b"] = OnlineStatus.Offline };
        var vm = CreateViewModel(data, probe: new HostStatusProbe(map));
        await vm.InitializeAsync();
        vm.ShowOnlineOnly = true;
        Assert.Equal(1, vm.FilteredCount);

        // 状态筛选生效时，行随检测结果变化即时进出可见集合。
        map["b"] = OnlineStatus.Online;
        await vm.RefreshManyAsync([vm.Rows.Single(r => r.Name == "B")]);

        Assert.Equal(2, vm.FilteredCount);
    }

    [Fact]
    public async Task ToggleGroupExpansion_IsExclusiveAndFillsMembers()
    {
        var group1 = new RemoteGroup { Name = "生产" };
        var group2 = new RemoteGroup { Name = "测试" };
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Groups = [group1, group2],
            Profiles =
            [
                new RemoteProfile { Name = "A", Host = "a", GroupId = group1.Id },
                new RemoteProfile { Name = "B", Host = "b", GroupId = group2.Id }
            ]
        };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();
        var g1 = vm.GroupFilters.Single(g => g.Id == group1.Id);
        var g2 = vm.GroupFilters.Single(g => g.Id == group2.Id);

        vm.ToggleGroupExpansion(g1);
        Assert.True(g1.IsExpanded);
        Assert.Equal(new[] { "A" }, g1.Members.Select(m => m.Name));

        // 展开是互斥的：展开 g2 时收起 g1 并清空其成员。
        vm.ToggleGroupExpansion(g2);
        Assert.False(g1.IsExpanded);
        Assert.True(g2.IsExpanded);
        Assert.Empty(g1.Members);
        Assert.Equal(new[] { "B" }, g2.Members.Select(m => m.Name));

        // 再次点击同一分组是收起。
        vm.ToggleGroupExpansion(g2);
        Assert.False(g2.IsExpanded);
        Assert.Empty(g2.Members);
    }

    [Fact]
    public async Task ToggleGroupExpansion_RejectsAllItemAndEmptyGroup()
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

        vm.ToggleGroupExpansion(vm.GroupFilters.Single(g => g.IsAll));
        Assert.False(vm.GroupFilters.Single(g => g.IsAll).IsExpanded);

        // 没有成员的分组不能展开。
        var empty = vm.GroupFilters.Single(g => g.Id == emptyGroup.Id);
        vm.ToggleGroupExpansion(empty);
        Assert.False(empty.IsExpanded);
    }

    [Fact]
    public async Task RebuildRows_AfterSave_PreservesExpandedGroup()
    {
        var group = new RemoteGroup { Name = "生产" };
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Groups = [group],
            Profiles = [new RemoteProfile { Name = "A", Host = "a", GroupId = group.Id }]
        };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();
        vm.ToggleGroupExpansion(vm.GroupFilters.Single(g => g.Id == group.Id));

        await vm.SaveProfileAsync(new RemoteProfile { Name = "B", Host = "b" }, null); // 触发 RebuildRows

        // GroupFilterItem 是重建后的新实例，展开状态被恢复，成员重新填充。
        var restored = vm.GroupFilters.Single(g => g.Id == group.Id);
        Assert.True(restored.IsExpanded);
        Assert.Equal(new[] { "A" }, restored.Members.Select(m => m.Name));
    }

    [Fact]
    public async Task Initialize_GroupBadges_ReflectOnlineCountsPerScope()
    {
        var group = new RemoteGroup { Name = "生产" };
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Groups = [group],
            Profiles =
            [
                new RemoteProfile { Name = "A", Host = "a", GroupId = group.Id },
                new RemoteProfile { Name = "B", Host = "b", GroupId = group.Id },
                new RemoteProfile { Name = "C", Host = "c" }
            ]
        };
        var map = new Dictionary<string, OnlineStatus>
        {
            ["a"] = OnlineStatus.Online,
            ["b"] = OnlineStatus.Offline,
            ["c"] = OnlineStatus.Online
        };
        var vm = CreateViewModel(data, probe: new HostStatusProbe(map));
        await vm.InitializeAsync();

        // 徽标文案是"在线/总数"。
        Assert.Equal("1/2", vm.GroupFilters.Single(g => g.Id == group.Id).CountText);
        Assert.Equal("1/1", vm.GroupFilters.Single(g => !g.IsAll && g.Id is null).CountText);
        Assert.Equal("2/3", vm.GroupFilters.Single(g => g.IsAll).CountText);
    }

    [Fact]
    public async Task RefreshProfilesView_CapsStaggerDelayBeyondFirst15Cards()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = Enumerable.Range(0, 17)
                .Select(i => new RemoteProfile { Name = $"H{i:00}", Host = $"h{i}" })
                .ToList()
        };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();

        // 前 15 张按 i*38ms 交错入场；之后封顶在 14*38ms，避免大量主机时最后一张等太久。
        for (var i = 0; i < 15; i++)
            Assert.Equal(TimeSpan.FromMilliseconds(i * 38), vm.Rows[i].StaggerDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(14 * 38), vm.Rows[15].StaggerDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(14 * 38), vm.Rows[16].StaggerDelay);
    }

    [Fact]
    public async Task RefreshOneAsync_CancelledBeforeProbe_RestoresPreviousStatus()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data);
        await vm.InitializeAsync();
        var row = vm.Rows.Single();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // 预先取消：排队等待信号量时即抛出，行必须恢复为检测前的 Online，而不是停留在 Checking。
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => vm.RefreshOneAsync(row, cts.Token));

        Assert.Equal(OnlineStatus.Online, row.Status);
        Assert.Equal("test", row.StatusMessage);
        Assert.Equal(1, vm.OnlineCount);
        Assert.Equal(0, vm.OfflineCount);
    }

    [Fact]
    public async Task RefreshOneAsync_CancelledDuringProbe_RestoresPreviousStatus()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data, probe: new SuccessThenHangProbe());
        await vm.InitializeAsync(); // 第一次探测成功：Online
        var row = vm.Rows.Single();
        using var cts = new CancellationTokenSource();

        var pending = vm.RefreshOneAsync(row, cts.Token);
        Assert.Equal(OnlineStatus.Checking, row.Status); // 已进入检测并挂起
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        // 恢复为第一次的 Online 快照，而不是挂起探测本会写入的 Offline。
        Assert.Equal(OnlineStatus.Online, row.Status);
        Assert.Equal("first", row.StatusMessage);
    }

    [Fact]
    public async Task CancelBackgroundWork_CancelsInProgressRefreshMany()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data, probe: new SuccessThenHangProbe());
        await vm.InitializeAsync(); // 第一次探测：Online
        var row = vm.Rows.Single();

        var pending = vm.RefreshManyAsync([row]); // 第二次探测挂起
        Assert.True(vm.IsBusy);
        vm.CancelBackgroundWork(); // 窗口关闭：取消进行中的"刷新所选"
        await pending;

        // 行恢复为检测前快照，忙状态复位，不会永远停在 Checking。
        Assert.Equal(OnlineStatus.Online, row.Status);
        Assert.Equal("first", row.StatusMessage);
        Assert.False(vm.IsBusy);
        Assert.Contains("已取消", vm.Notice);
    }

    [Fact]
    public async Task RefreshAllAsync_CancelsInProgressRefreshMany()
    {
        var data = new AppData
        {
            AutoRefreshSeconds = 0,
            Profiles = [new RemoteProfile { Name = "A", Host = "a" }]
        };
        var vm = CreateViewModel(data, probe: new HangOnSecondProbe());
        await vm.InitializeAsync(); // 第一次探测：Online
        var row = vm.Rows.Single();

        var many = vm.RefreshManyAsync([row]); // 第二次探测挂起
        Assert.True(vm.IsBusy);
        var all = vm.RefreshAllAsync(); // 取消"刷新所选"，第三次探测立即完成
        await all;
        await many; // 被取代的批次自行消化取消，不抛出

        Assert.Equal(OnlineStatus.Online, row.Status);
        Assert.False(vm.IsBusy);
        Assert.Equal("检测完成：1 个在线，0 个不可用。", vm.Notice);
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
