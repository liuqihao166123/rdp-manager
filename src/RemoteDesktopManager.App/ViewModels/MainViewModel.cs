using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Core.Validation;
using RemoteDesktopManager.Infrastructure.Exchange;

namespace RemoteDesktopManager.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly IProfileStore _store;
    private readonly IStatusProbe _probe;
    private readonly ICredentialService _credentials;
    private readonly IRdpConnectionLauncher _launcher;
    private readonly IDataExchangeService _exchange;
    private readonly IUpdateService _updates;
    private readonly SemaphoreSlim _probeLimit = new(8);
    private readonly SemaphoreSlim _updateGate = new(1, 1);
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly DispatcherTimer _updateLabelResetTimer;
    private CancellationTokenSource? _refreshCts;
    private CancellationTokenSource? _updateCts;
    private AppData _data = new();
    private string _searchText = string.Empty;
    private GroupFilterItem? _selectedGroup;
    private ProfileRowViewModel? _selectedProfile;
    private string _notice = "正在加载配置…";
    private bool _isBusy;
    private int _onlineCount;
    private int _offlineCount;
    private int _filteredCount;
    private string _trimmedSearchText = string.Empty;
    private string _updateLabel = "检测更新";
    private bool _isChecking;
    private UpdateInfo? _availableUpdate;
    private StatusFilter _statusFilter = StatusFilter.All;

    /// <summary>卡片网格的状态筛选，与分组、搜索三者叠加生效。</summary>
    private enum StatusFilter { All, Online, Offline }

    public ObservableCollection<ProfileRowViewModel> Rows { get; } = [];
    public ObservableCollection<GroupFilterItem> GroupFilters { get; } = [];

    public ICollectionView ProfilesView { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value)) return;
            // 逐字输入时防抖，避免每次按键都对全部行跑一遍过滤。
            _searchDebounce.Stop();
            _searchDebounce.Start();
        }
    }
    public GroupFilterItem? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (!SetProperty(ref _selectedGroup, value)) return;
            OnPropertyChanged(nameof(ScopeTitle));
            OnPropertyChanged(nameof(ScopeSubtitle));
            RefreshProfilesView();
        }
    }
    public ProfileRowViewModel? SelectedProfile { get => _selectedProfile; set => SetProperty(ref _selectedProfile, value); }
    public string Notice { get => _notice; set => SetProperty(ref _notice, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public int TotalCount => Rows.Count;
    public int FilteredCount => _filteredCount;
    public bool HasNoProfiles => TotalCount == 0;
    public bool HasNoFilteredProfiles => TotalCount > 0 && FilteredCount == 0;

    /// <summary>网格是否有内容可显示；为 false 时由空态占位。</summary>
    public bool HasVisibleProfiles => FilteredCount > 0;
    public int OnlineCount => _onlineCount;
    public int OfflineCount => _offlineCount;
    public IReadOnlyList<RemoteGroup> Groups => _data.Groups;
    public AppData Data => _data;

    // ── 状态筛选段（三个互斥的绑定，RadioButton 直接双向绑） ──
    public bool ShowAll
    {
        get => _statusFilter == StatusFilter.All;
        set { if (value) SetStatusFilter(StatusFilter.All); }
    }
    public bool ShowOnlineOnly
    {
        get => _statusFilter == StatusFilter.Online;
        set { if (value) SetStatusFilter(StatusFilter.Online); }
    }
    public bool ShowOfflineOnly
    {
        get => _statusFilter == StatusFilter.Offline;
        set { if (value) SetStatusFilter(StatusFilter.Offline); }
    }

    private void SetStatusFilter(StatusFilter filter)
    {
        if (_statusFilter == filter) return;
        _statusFilter = filter;
        OnPropertyChanged(nameof(ShowAll));
        OnPropertyChanged(nameof(ShowOnlineOnly));
        OnPropertyChanged(nameof(ShowOfflineOnly));
        RefreshProfilesView();
    }

    // ── 主区标题与统计卡文案 ──
    public string ScopeTitle => SelectedGroup switch
    {
        null or { IsAll: true } => "全部主机",
        var g => g.Name
    };

    public string ScopeSubtitle => SelectedGroup is null or { IsAll: true }
        ? "集中管理 Windows 远程桌面，并快速确认目标是否在线"
        : $"该分组共 {SelectedGroup.Count} 台主机";

    public string MonitorLabel => _data.AutoRefreshSeconds > 0 ? "实时监测中" : "手动检测";

    public string TotalSummary => $"{_data.Groups.Count} 个分组 · {TotalCount} 台在册";

    public string AvailabilityText => TotalCount == 0
        ? "尚无数据"
        : $"可用率 {(int)Math.Round(OnlineCount * 100.0 / TotalCount)}%";

    public string OfflineSummary => OfflineCount == 0 ? "全部可达" : "等待重试";

    /// <summary>最近一次成功检测的时刻；没有任何检测结果时显示占位。</summary>
    public string LastCheckedText
    {
        get
        {
            var latest = Rows.Select(r => r.Snapshot.CheckedAt).Where(t => t is not null).Max();
            return latest?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        }
    }

    public string LastCheckedSummary
    {
        get
        {
            var checked_ = Rows.Count(r => r.Snapshot.CheckedAt is not null);
            return checked_ == 0 ? "尚无记录" : $"已检测 {checked_}/{TotalCount} 台";
        }
    }

    public string UpdateLabel { get => _updateLabel; private set => SetProperty(ref _updateLabel, value); }
    public bool IsCheckingForUpdates
    {
        get => _isChecking;
        private set
        {
            if (!SetProperty(ref _isChecking, value)) return;
            OnPropertyChanged(nameof(CanCheckForUpdates));
        }
    }
    public bool CanCheckForUpdates => !IsCheckingForUpdates;
    public bool HasAvailableUpdate => AvailableUpdate is not null;
    public UpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set
        {
            if (!SetProperty(ref _availableUpdate, value)) return;
            OnPropertyChanged(nameof(HasAvailableUpdate));
        }
    }
    public Version CurrentVersion { get; } = NormalizeVersion(typeof(MainViewModel).Assembly.GetName().Version);
    public string CurrentVersionText => FormatVersion(CurrentVersion);

    /// <summary>自动刷新开关的侧栏文案，随当前设置变化。</summary>
    public string AutoRefreshLabel => _data.AutoRefreshSeconds > 0
        ? $"自动刷新：每 {_data.AutoRefreshSeconds} 秒"
        : "自动刷新：已关闭";
    public string ThemeLabel => _data.Theme switch
    {
        "Dark" => "主题：深色",
        "Light" => "主题：浅色",
        _ => "主题：跟随系统"
    };

    public MainViewModel(
        IProfileStore store,
        IStatusProbe probe,
        ICredentialService credentials,
        IRdpConnectionLauncher launcher,
        IDataExchangeService exchange,
        IUpdateService updateService)
    {
        _store = store;
        _probe = probe;
        _credentials = credentials;
        _launcher = launcher;
        _exchange = exchange;
        _updates = updateService;
        ProfilesView = CollectionViewSource.GetDefaultView(Rows);
        ProfilesView.Filter = Filter;

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); RefreshProfilesView(); };
        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += AutoRefreshTick;
        _updateLabelResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _updateLabelResetTimer.Tick += (_, _) => ResetUpdateLabel();
    }

    public async Task InitializeAsync()
    {
        // D2: 清理上次崩溃遗留的 TERMSRV/ 临时凭据（补偿 CleanupWhenExitedAsync 未能执行的撤销）
        try { await _launcher.CleanupOrphanedCredentialsAsync(); }
        catch { /* 启动清理尽力而为，不阻断加载 */ }
        _data = await _store.LoadAsync();
        OnPropertyChanged(nameof(AutoRefreshLabel));
        OnPropertyChanged(nameof(ThemeLabel));
        OnPropertyChanged(nameof(MonitorLabel));
        RebuildRows();
        Notice = _store.LastRecoveryNotice
            ?? (Rows.Count == 0 ? "还没有远程桌面，点击“新增连接”开始。" : $"已加载 {Rows.Count} 个远程桌面。");
        ConfigureAutoRefresh();
        await RefreshAllAsync();
    }

    public void InitializeView()
    {
        // Kept for explicit initialization from the window before first use.
    }

    /// <summary>停止后台计时与检测；窗口关闭时调用，避免任务在应用退出后继续运行。</summary>
    public void CancelBackgroundWork()
    {
        _autoRefreshTimer.Stop();
        _searchDebounce.Stop();
        _updateLabelResetTimer.Stop();
        try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
        try { _updateCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    public async Task<UpdateInfo?> CheckForUpdatesAsync(bool manual)
    {
        if (!await _updateGate.WaitAsync(0)) return null;

        using var cts = new CancellationTokenSource();
        _updateCts = cts;
        IsCheckingForUpdates = true;
        _updateLabelResetTimer.Stop();
        UpdateLabel = "正在检测更新…";
        try
        {
            var result = await _updates.CheckLatestAsync(CurrentVersion, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable:
                    var update = result.Update!;
                    AvailableUpdate = update;
                    UpdateLabel = $"发现新版本 {update.VersionText}";
                    if (!manual && string.Equals(
                        _data.IgnoredUpdateVersion,
                        update.VersionText,
                        StringComparison.Ordinal))
                        return null;
                    return update;

                case UpdateCheckStatus.UpToDate:
                    AvailableUpdate = null;
                    if (manual)
                    {
                        UpdateLabel = "当前已是最新版";
                        Notice = $"当前版本 {CurrentVersionText} 已是最新版。";
                        _updateLabelResetTimer.Start();
                    }
                    else
                    {
                        ResetUpdateLabel();
                    }
                    return null;

                case UpdateCheckStatus.Failed:
                    ResetUpdateLabel();
                    if (manual)
                        Notice = $"检查更新失败：{result.ErrorMessage}";
                    return null;

                default:
                    throw new InvalidOperationException($"未知的更新检查状态：{result.Status}");
            }
        }
        catch (OperationCanceledException)
        {
            ResetUpdateLabel();
            return null;
        }
        catch
        {
            ResetUpdateLabel();
            throw;
        }
        finally
        {
            IsCheckingForUpdates = false;
            if (ReferenceEquals(_updateCts, cts)) _updateCts = null;
            _updateGate.Release();
        }
    }

    public async Task IgnoreUpdateAsync(UpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(update);
        _data.IgnoredUpdateVersion = update.VersionText;
        await SaveAsync();
        Notice = $"已忽略版本 {update.VersionText}；发现更高版本时仍会提醒。";
    }

    private void ResetUpdateLabel()
    {
        _updateLabelResetTimer.Stop();
        UpdateLabel = AvailableUpdate is null
            ? "检测更新"
            : $"发现新版本 {AvailableUpdate.VersionText}";
    }

    private static Version NormalizeVersion(Version? version)
    {
        version ??= new Version(1, 0);
        return new Version(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build),
            Math.Max(0, version.Revision));
    }

    private static string FormatVersion(Version version) => version.Revision > 0
        ? version.ToString(4)
        : version.Build > 0
            ? version.ToString(3)
            : version.ToString(2);

    /// <summary>设置自动刷新间隔（秒）并持久化；传 0 或负值表示关闭。</summary>
    public async Task SetAutoRefreshAsync(int seconds)
    {
        _data.AutoRefreshSeconds = Math.Max(0, seconds);
        await SaveAsync();
        ConfigureAutoRefresh();
        OnPropertyChanged(nameof(AutoRefreshLabel));
        OnPropertyChanged(nameof(MonitorLabel));
        Notice = _data.AutoRefreshSeconds > 0 ? $"已开启自动刷新，每 {_data.AutoRefreshSeconds} 秒检测一次。" : "已关闭自动刷新。";
    }

    /// <summary>在 90 秒自动刷新与关闭之间切换并持久化。</summary>
    public Task ToggleAutoRefreshAsync() => SetAutoRefreshAsync(_data.AutoRefreshSeconds > 0 ? 0 : 90);


    public async Task SetThemeAsync(string theme)
    {
        if (theme is not ("System" or "Light" or "Dark")) throw new ArgumentException("不支持的主题设置。");
        _data.Theme = theme;
        await SaveAsync();
        OnPropertyChanged(nameof(ThemeLabel));
        Notice = ThemeLabel;
    }

    public async Task SaveProfileAsync(RemoteProfile profile, char[]? password)
    {
        profile.Name = profile.Name.Trim();
        profile.Host = profile.Host.Trim();
        profile.Username = profile.Username.Trim();
        profile.Tags = ProfileValidator.NormalizeTags(profile.Tags);
        profile.UpdatedAt = DateTimeOffset.Now;
        var index = _data.Profiles.FindIndex(p => p.Id == profile.Id);
        if (index >= 0) _data.Profiles[index] = profile;
        else
        {
            profile.CreatedAt = profile.UpdatedAt;
            _data.Profiles.Add(profile);
        }
        if (password is { Length: > 0 })
        {
            try { await _credentials.SaveAsync(profile.Id, profile.Username, password); }
            finally { Array.Clear(password); }
        }
        await SaveAsync();
        RebuildRows(profile.Id);
        Notice = $"已保存“{profile.Name}”。";
    }

    public async Task DeleteSelectedAsync()
    {
        if (SelectedProfile is null) return;
        await DeleteProfilesAsync([SelectedProfile]);
    }

    public async Task DeleteProfilesAsync(IEnumerable<ProfileRowViewModel> rows)
    {
        var profiles = rows.Select(r => r.Model).DistinctBy(p => p.Id).ToList();
        if (profiles.Count == 0) return;
        foreach (var profile in profiles)
            await _credentials.ClearAsync(profile.Id, profile.Host, profile.Port);
        var ids = profiles.Select(p => p.Id).ToHashSet();
        _data.Profiles.RemoveAll(p => ids.Contains(p.Id));
        await SaveAsync();
        RebuildRows();
        Notice = profiles.Count == 1 ? $"已删除 {profiles[0].Name}。" : $"已删除 {profiles.Count} 个远程桌面。";
    }

    public async Task ClearCredentialAsync(RemoteProfile profile)
        => await ClearCredentialsCore([profile]);

    public async Task ClearCredentialsAsync(IEnumerable<ProfileRowViewModel> rows)
    {
        var profiles = rows.Select(r => r.Model).DistinctBy(p => p.Id).ToList();
        await ClearCredentialsCore(profiles);
    }

    private async Task ClearCredentialsCore(IList<RemoteProfile> profiles)
    {
        if (profiles.Count == 0) return;
        foreach (var profile in profiles)
            await _credentials.ClearAsync(profile.Id, profile.Host, profile.Port);
        Notice = profiles.Count == 1 ? $"已清除 {profiles[0].Name} 的凭据。" : $"已清除 {profiles.Count} 个连接的凭据。";
    }

    public Task<bool> HasCredentialAsync(Guid profileId) => _credentials.ExistsAsync(profileId);

    public async Task ConnectAsync(ProfileRowViewModel? row = null)
    {
        row ??= SelectedProfile;
        if (row is null) return;
        var hasCredential = await _credentials.ExistsAsync(row.Model.Id);
        Notice = hasCredential
            ? $"正在激活“{row.Name}”保存的凭据并打开远程桌面…"
            : $"“{row.Name}”未保存密码，Windows 远程桌面将要求输入凭据。";
        try
        {
            await _launcher.LaunchAsync(row.Model);
            Notice = hasCredential
                ? $"已激活 {row.Name} 的保存凭据并启动 Windows 远程桌面。"
                : $"已启动 {row.Name}；该连接没有保存密码。";
        }
        catch (OperationCanceledException) { Notice = $"已取消 {row.Name} 的连接。"; }
        catch (Exception ex)
        {
            Notice = $"无法启动 {row.Name} 的远程桌面连接：{ex.Message}";
            throw;
        }
    }

    public async Task RefreshOneAsync(ProfileRowViewModel? row = null, CancellationToken cancellationToken = default)
    {
        row ??= SelectedProfile;
        if (row is null) return;
        var previous = row.Snapshot;
        ApplyStatus(row, new StatusSnapshot(OnlineStatus.Checking, null, "正在检测…"));
        try
        {
            await _probeLimit.WaitAsync(cancellationToken);
            try { ApplyStatus(row, await _probe.ProbeAsync(row.Model.Host, row.Model.Port, cancellationToken)); }
            finally { _probeLimit.Release(); }
        }
        catch (OperationCanceledException)
        {
            // 整批被取消时（例如仍在排队等待信号量），把行恢复为检测前状态，避免永久停留在 Checking。
            ApplyStatus(row, previous);
            throw;
        }
    }

    public async Task RefreshManyAsync(IEnumerable<ProfileRowViewModel> rows, CancellationToken cancellationToken = default)
    {
        var selected = rows.DistinctBy(r => r.Model.Id).ToList();
        if (selected.Count == 0) return;
        // 防重入：与批量检测共用 _refreshCts（后到者取消先到者），并链接调用方的取消。
        try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _refreshCts = cts;
        IsBusy = true;
        Notice = selected.Count == 1 ? $"正在检测 {selected[0].Name}…" : $"正在检测 {selected.Count} 个所选连接…";
        try
        {
            await Task.WhenAll(selected.Select(r => RefreshOneAsync(r, cts.Token)));
            var online = selected.Count(r => r.Status == OnlineStatus.Online);
            var unavail = selected.Count(r => r.Status is OnlineStatus.Offline or OnlineStatus.Error);
            Notice = selected.Count == 1 ? $"已检测 {selected[0].Name}。" : $"所选连接检测完成：{online} 个在线，{unavail} 个不可用。";
        }
        catch (OperationCanceledException)
        {
            // 仍持有 _refreshCts 时才提示取消；已被后到批次取代时保持安静，避免覆盖新批次的提示。
            if (ReferenceEquals(_refreshCts, cts)) Notice = "已取消状态检测。";
        }
        finally
        {
            // 只有未被取代的批次才复位忙状态；被取代时由后到者管理 IsBusy 与 _refreshCts。
            if (ReferenceEquals(_refreshCts, cts))
            {
                IsBusy = false;
                _refreshCts = null;
            }
        }
    }

    public Task RefreshAllAsync() => RefreshAllInternalAsync(silent: false);

    private async Task RefreshAllInternalAsync(bool silent)
    {
        if (Rows.Count == 0) return;

        // 防重入：再次触发时取消上一批检测，避免多批叠加。每次调用持有并释放自己的 CTS。
        try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
        using var cts = new CancellationTokenSource();
        _refreshCts = cts;
        var token = cts.Token;

        if (!silent) { IsBusy = true; Notice = $"正在检测 {Rows.Count} 个远程桌面…"; }
        try
        {
            await Task.WhenAll(Rows.Select(r => RefreshOneAsync(r, token)));
            if (!silent) Notice = $"检测完成：{OnlineCount} 个在线，{OfflineCount} 个不可用。";
        }
        catch (OperationCanceledException)
        {
            if (!silent) Notice = "已取消状态检测。";
        }
        finally
        {
            if (!silent) IsBusy = false;
            if (ReferenceEquals(_refreshCts, cts)) _refreshCts = null;
        }
    }

    private async void AutoRefreshTick(object? sender, EventArgs e)
    {
        if (IsBusy) return; // 手动检测进行中，跳过本次自动刷新
        try { await RefreshAllInternalAsync(silent: true); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { /* 后台静默刷新，忽略瞬时错误 */ }
    }

    private void ConfigureAutoRefresh()
    {
        _autoRefreshTimer.Stop();
        var seconds = _data.AutoRefreshSeconds;
        if (seconds <= 0) return;
        _autoRefreshTimer.Interval = TimeSpan.FromSeconds(Math.Max(15, seconds));
        _autoRefreshTimer.Start();
    }

    public async Task AddGroupAsync(string name)
    {
        var normalized = name.Trim();
        if (normalized.Length == 0) throw new ArgumentException("分组名称不能为空。");
        if (_data.Groups.Any(g => string.Equals(g.Name, normalized, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("已存在同名分组。");
        _data.Groups.Add(new RemoteGroup { Name = normalized });
        await SaveAsync();
        RebuildRows();
    }

    public async Task DeleteSelectedGroupAsync()
    {
        if (SelectedGroup?.Id is not Guid id) return;
        _data.Groups.RemoveAll(g => g.Id == id);
        foreach (var profile in _data.Profiles.Where(p => p.GroupId == id)) profile.GroupId = null;
        await SaveAsync();
        RebuildRows();
        Notice = "分组已删除，原连接已移至“未分组”。";
    }

    public async Task ReplaceDataAsync(AppData data)
    {
        // 恢复前清理现有 profile 在凭据管理器中的记录，避免孤儿凭据残留
        var cleared = 0;
        foreach (var profile in _data.Profiles)
        {
            try
            {
                if (await _credentials.ExistsAsync(profile.Id))
                {
                    await _credentials.ClearAsync(profile.Id, profile.Host, profile.Port);
                    cleared++;
                }
            }
            catch { /* 尽力清理，不阻断恢复流程 */ }
        }
        _data = data;
        await SaveAsync();
        RebuildRows();
        ConfigureAutoRefresh();
        OnPropertyChanged(nameof(AutoRefreshLabel));
        Notice = cleared > 0
            ? $"已恢复 {Rows.Count} 个远程桌面；已清理 {cleared} 条旧凭据，新凭据未导入。"
            : $"已恢复 {Rows.Count} 个远程桌面；凭据未导入。";
    }

    /// <summary>C4: batch merge - single save + single RebuildRows.</summary>
    public async Task MergeImportedProfilesBatchAsync(IEnumerable<(RemoteProfile imported, RemoteProfile? replace)> items)
    {
        Guid? lastId = null;
        foreach (var (imported, replace) in items)
        {
            if (replace is not null)
            {
                imported.Id = replace.Id; imported.GroupId = replace.GroupId; imported.CreatedAt = replace.CreatedAt;
                var idx = _data.Profiles.FindIndex(p => p.Id == replace.Id);
                if (idx >= 0) _data.Profiles[idx] = imported;
                else { imported.Id = Guid.NewGuid(); imported.CreatedAt = imported.UpdatedAt = DateTimeOffset.Now; _data.Profiles.Add(imported); }
            }
            else { imported.Id = Guid.NewGuid(); imported.CreatedAt = imported.UpdatedAt = DateTimeOffset.Now; _data.Profiles.Add(imported); }
            lastId = imported.Id;
        }
        await SaveAsync();
        RebuildRows(lastId);
    }

    public async Task MergeImportedProfileAsync(RemoteProfile imported, RemoteProfile? replace = null)
    {
        if (replace is not null)
        {
            imported.Id = replace.Id;
            imported.GroupId = replace.GroupId;
            imported.CreatedAt = replace.CreatedAt;
            var index = _data.Profiles.FindIndex(p => p.Id == replace.Id);
            if (index >= 0) _data.Profiles[index] = imported;
            else { imported.Id = Guid.NewGuid(); imported.CreatedAt = imported.UpdatedAt = DateTimeOffset.Now; _data.Profiles.Add(imported); }
        }
        else
        {
            imported.Id = Guid.NewGuid();
            imported.CreatedAt = imported.UpdatedAt = DateTimeOffset.Now;
            _data.Profiles.Add(imported);
        }
        await SaveAsync();
        RebuildRows(imported.Id);
    }

    public RemoteProfile? FindConflict(RemoteProfile profile) => _data.Profiles.FirstOrDefault(p =>
        EndpointFormatter.NormalizeHost(p.Host) == EndpointFormatter.NormalizeHost(profile.Host) &&
        p.Port == profile.Port && string.Equals(p.Username, profile.Username, StringComparison.OrdinalIgnoreCase));

    public Task ExportJsonAsync(string path) => _exchange.ExportJsonAsync(path, _data);
    public Task<AppData> ImportJsonAsync(string path) => _exchange.ImportJsonAsync(path);
    public Task<List<RemoteProfile>> ImportRdpAsync(IEnumerable<string> paths) => _exchange.ImportRdpAsync(paths);
    public Task ExportRdpAsync(string directory, IEnumerable<RemoteProfile> profiles) => _exchange.ExportRdpAsync(directory, profiles);

    private async Task SaveAsync() => await _store.SaveAsync(_data);

    private void RebuildRows(Guid? selectId = null)
    {
        var previousIsAll = SelectedGroup?.IsAll == true;
        var previousId = SelectedGroup?.Id;
        var previousWasUngrouped = SelectedGroup is { IsAll: false, Id: null };
        var previousExpandedId = GroupFilters.FirstOrDefault(g => g.IsExpanded)?.Id;
        var hadExpanded = GroupFilters.Any(g => g.IsExpanded);

        // F5: preserve status snapshots across rebuild
        var prevStatuses = Rows.ToDictionary(r => r.Model.Id, r => r.Snapshot);

        Rows.Clear();
        foreach (var profile in _data.Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var group = _data.Groups.FirstOrDefault(g => g.Id == profile.GroupId)?.Name ?? "未分组";
            var row = new ProfileRowViewModel(profile, group);
            if (prevStatuses.TryGetValue(profile.Id, out var snap)) row.SetStatus(snap);
            Rows.Add(row);
        }
        // B2: single GroupBy instead of O(k*n) repeated Count() calls
        // B2: single pass — non-nullable Guid key, null group counted separately
        var ungroupedCount = _data.Profiles.Count(p => p.GroupId is null);
        var cntByGroup = _data.Profiles
            .Where(p => p.GroupId.HasValue)
            .GroupBy(p => p.GroupId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        // 在线计数在 RefreshGroupOnlineCounts 里统一回填（首次构造时全为 0，探测完成后更新）
        GroupFilters.Clear();
        GroupFilters.Add(new GroupFilterItem(null, "全部主机", isAll: true,
            count: _data.Profiles.Count, accentKey: "AccentBrush"));
        GroupFilters.Add(new GroupFilterItem(null, "未分组",
            count: ungroupedCount, accentKey: "TextTertiaryBrush"));
        var palette = new[] { "AccentBrush", "VioletBrush", "SuccessBrush", "WarningBrush", "DangerBrush" };
        var paletteIndex = 0;
        foreach (var group in _data.Groups.OrderBy(g => g.Name))
        {
            GroupFilters.Add(new GroupFilterItem(group.Id, group.Name,
                count: cntByGroup.GetValueOrDefault(group.Id),
                accentKey: palette[paletteIndex++ % palette.Length]));
        }
        SelectedGroup = previousIsAll
            ? GroupFilters[0]
            : previousId is Guid prevGid
                ? GroupFilters.FirstOrDefault(g => g.Id == prevGid) ?? GroupFilters[0]
                : previousWasUngrouped
                    ? GroupFilters.FirstOrDefault(g => !g.IsAll && g.Id is null) ?? GroupFilters[0]
                    : GroupFilters[0];

        // 恢复展开状态：重建前展开的分组若仍存在则继续展开
        if (hadExpanded)
        {
            var restore = GroupFilters.FirstOrDefault(g => !g.IsAll && g.Id == previousExpandedId);
            if (restore is { CanExpand: true }) restore.IsExpanded = true;
        }

        SelectedProfile = Rows.FirstOrDefault(r => r.Model.Id == selectId);
        RecountStatuses();
        RefreshGroupOnlineCounts();
        RefreshProfilesView();
        RefreshExpandedMembers();
        OnPropertyChanged(nameof(ScopeTitle));
        OnPropertyChanged(nameof(ScopeSubtitle));
        OnPropertyChanged(nameof(TotalSummary));
    }

    private bool Filter(object item)
    {
        if (item is not ProfileRowViewModel row) return false;
        if (SelectedGroup is { IsAll: false })
        {
            if (SelectedGroup.Id is Guid id && row.Model.GroupId != id) return false;
            if (SelectedGroup.Id is null && row.Model.GroupId is not null) return false;
        }
        // 状态筛选：Error 与 Offline 同归"离线"，与统计卡的口径保持一致。
        if (_statusFilter != StatusFilter.All)
        {
            var bucket = Bucket(row.Status);
            if (_statusFilter == StatusFilter.Online && bucket != StatusBucket.Online) return false;
            if (_statusFilter == StatusFilter.Offline && bucket != StatusBucket.Offline) return false;
        }
        if (string.IsNullOrWhiteSpace(_trimmedSearchText)) return true;
        var text = _trimmedSearchText;
        return row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Endpoint.Contains(text, StringComparison.OrdinalIgnoreCase)
            || row.Username.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.GroupName.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Tags.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.Model.Notes.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    // 设置状态并按需增量维护在线/离线计数，避免每次状态变化都对全部行重新计数（批量检测时的 O(n²)）。
    private void ApplyStatus(ProfileRowViewModel row, StatusSnapshot snapshot)
    {
        var before = Bucket(row.Status);
        row.SetStatus(snapshot);
        var after = Bucket(row.Status);
        // 检测时间变了，"最近检测"卡片始终要跟着更新
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(LastCheckedSummary));
        if (before == after) return;
        if (before == StatusBucket.Online) _onlineCount--;
        else if (before == StatusBucket.Offline) _offlineCount--;
        if (after == StatusBucket.Online) _onlineCount++;
        else if (after == StatusBucket.Offline) _offlineCount++;
        NotifyCounts();
        RefreshGroupOnlineCounts();
        // 状态筛选生效时，行的可见性会随状态变化，需要重算过滤结果
        if (_statusFilter != StatusFilter.All) RefreshProfilesView();
    }

    private void RecountStatuses()
    {
        _onlineCount = Rows.Count(r => Bucket(r.Status) == StatusBucket.Online);
        _offlineCount = Rows.Count(r => Bucket(r.Status) == StatusBucket.Offline);
        NotifyCounts();
    }

    private enum StatusBucket { Neither, Online, Offline }

    private static StatusBucket Bucket(OnlineStatus status) => status switch
    {
        OnlineStatus.Online => StatusBucket.Online,
        OnlineStatus.Offline or OnlineStatus.Error => StatusBucket.Offline,
        _ => StatusBucket.Neither
    };

    /// <summary>把各分组的在线计数回填到侧栏徽标；状态探测完成后调用。</summary>
    private void RefreshGroupOnlineCounts()
    {
        var onlineByGroup = Rows.Where(r => Bucket(r.Status) == StatusBucket.Online)
            .Where(r => r.Model.GroupId.HasValue)
            .GroupBy(r => r.Model.GroupId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());
        var ungroupedOnline = Rows.Count(r => r.Model.GroupId is null && Bucket(r.Status) == StatusBucket.Online);
        var totalOnline = Rows.Count(r => Bucket(r.Status) == StatusBucket.Online);

        foreach (var filter in GroupFilters)
        {
            filter.OnlineCount = filter switch
            {
                { IsAll: true } => totalOnline,
                { Id: null } => ungroupedOnline,
                { Id: Guid id } => onlineByGroup.GetValueOrDefault(id),
            };
        }
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(HasNoProfiles));
        OnPropertyChanged(nameof(HasNoFilteredProfiles));
        OnPropertyChanged(nameof(HasVisibleProfiles));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(OfflineCount));
        OnPropertyChanged(nameof(AvailabilityText));
        OnPropertyChanged(nameof(OfflineSummary));
        OnPropertyChanged(nameof(TotalSummary));
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(LastCheckedSummary));
    }

    private void RefreshProfilesView()
    {
        _trimmedSearchText = SearchText.Trim();
        ProfilesView.Refresh();
        var visible = ProfilesView.Cast<ProfileRowViewModel>().ToList();
        _filteredCount = visible.Count;

        // 交错入场：只对前若干张生效，避免大量主机时最后一张要等太久。
        for (var i = 0; i < visible.Count; i++)
            visible[i].StaggerDelay = TimeSpan.FromMilliseconds(Math.Min(i, 14) * 38);

        OnPropertyChanged(nameof(FilteredCount));
        OnPropertyChanged(nameof(HasNoProfiles));
        OnPropertyChanged(nameof(HasNoFilteredProfiles));
        OnPropertyChanged(nameof(HasVisibleProfiles));
    }

    /// <summary>刷新侧栏展开分组的成员预览。</summary>
    private void RefreshExpandedMembers()
    {
        foreach (var group in GroupFilters)
        {
            group.Members.Clear();
            if (!group.IsExpanded) continue;
            foreach (var row in Rows.Where(r => group.Id is Guid id ? r.Model.GroupId == id : r.Model.GroupId is null))
                group.Members.Add(row);
        }
    }

    /// <summary>展开指定分组（同时收起其他分组），由侧栏箭头触发。</summary>
    public void ToggleGroupExpansion(GroupFilterItem group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!group.CanExpand) return;
        var willExpand = !group.IsExpanded;
        foreach (var g in GroupFilters) g.IsExpanded = false;
        group.IsExpanded = willExpand;
        RefreshExpandedMembers();
    }
}
