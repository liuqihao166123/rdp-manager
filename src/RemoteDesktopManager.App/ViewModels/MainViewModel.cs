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
    private readonly DataExchangeService _exchange;
    private readonly SemaphoreSlim _probeLimit = new(8);
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _autoRefreshTimer;
    private CancellationTokenSource? _refreshCts;
    private AppData _data = new();
    private string _searchText = string.Empty;
    private GroupFilterItem? _selectedGroup;
    private ProfileRowViewModel? _selectedProfile;
    private string _notice = "正在加载配置…";
    private bool _isBusy;
    private int _onlineCount;
    private int _offlineCount;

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
        set { if (SetProperty(ref _selectedGroup, value)) ProfilesView.Refresh(); }
    }
    public ProfileRowViewModel? SelectedProfile { get => _selectedProfile; set => SetProperty(ref _selectedProfile, value); }
    public string Notice { get => _notice; set => SetProperty(ref _notice, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public int TotalCount => Rows.Count;
    public int OnlineCount => _onlineCount;
    public int OfflineCount => _offlineCount;
    public IReadOnlyList<RemoteGroup> Groups => _data.Groups;
    public AppData Data => _data;

    /// <summary>自动刷新开关的侧栏文案，随当前设置变化。</summary>
    public string AutoRefreshLabel => _data.AutoRefreshSeconds > 0
        ? $"自动刷新：每 {_data.AutoRefreshSeconds} 秒"
        : "自动刷新：已关闭";

    public MainViewModel(IProfileStore store, IStatusProbe probe, ICredentialService credentials, IRdpConnectionLauncher launcher, DataExchangeService exchange)
    {
        _store = store;
        _probe = probe;
        _credentials = credentials;
        _launcher = launcher;
        _exchange = exchange;
        ProfilesView = CollectionViewSource.GetDefaultView(Rows);
        ProfilesView.Filter = Filter;

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); ProfilesView.Refresh(); };
        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += AutoRefreshTick;
    }

    public async Task InitializeAsync()
    {
        _data = await _store.LoadAsync();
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
        try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>在 90 秒自动刷新与关闭之间切换并持久化。</summary>
    public async Task ToggleAutoRefreshAsync()
    {
        _data.AutoRefreshSeconds = _data.AutoRefreshSeconds > 0 ? 0 : 90;
        await SaveAsync();
        ConfigureAutoRefresh();
        OnPropertyChanged(nameof(AutoRefreshLabel));
        Notice = _data.AutoRefreshSeconds > 0 ? $"已开启自动刷新，每 {_data.AutoRefreshSeconds} 秒检测一次。" : "已关闭自动刷新。";
    }

    public async Task SaveProfileAsync(RemoteProfile profile, string? password)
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
        if (!string.IsNullOrEmpty(password)) await _credentials.SaveAsync(profile.Id, profile.Username, password);
        await SaveAsync();
        RebuildRows(profile.Id);
        Notice = $"已保存“{profile.Name}”。";
    }

    public async Task DeleteSelectedAsync()
    {
        if (SelectedProfile is null) return;
        var profile = SelectedProfile.Model;
        await _credentials.ClearAsync(profile.Id, profile.Host, profile.Port);
        _data.Profiles.RemoveAll(p => p.Id == profile.Id);
        await SaveAsync();
        RebuildRows();
        Notice = $"已删除“{profile.Name}”。";
    }

    public async Task ClearCredentialAsync(RemoteProfile profile)
    {
        await _credentials.ClearAsync(profile.Id, profile.Host, profile.Port);
        Notice = $"已清除“{profile.Name}”的凭据。";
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
        await _launcher.LaunchAsync(row.Model);
        Notice = hasCredential
            ? $"已激活“{row.Name}”的保存凭据并启动 Windows 远程桌面。"
            : $"已启动“{row.Name}”；该连接没有保存密码。";
    }

    public async Task RefreshOneAsync(ProfileRowViewModel? row = null, CancellationToken cancellationToken = default)
    {
        row ??= SelectedProfile;
        if (row is null) return;
        ApplyStatus(row, new StatusSnapshot(OnlineStatus.Checking, null, "正在检测…"));
        await _probeLimit.WaitAsync(cancellationToken);
        try { ApplyStatus(row, await _probe.ProbeAsync(row.Model.Host, row.Model.Port, cancellationToken)); }
        finally { _probeLimit.Release(); }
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
        catch { /* 后台静默刷新，忽略瞬时错误 */ }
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
        _data = data;
        await SaveAsync();
        RebuildRows();
        ConfigureAutoRefresh();
        OnPropertyChanged(nameof(AutoRefreshLabel));
        Notice = $"已恢复 {Rows.Count} 个远程桌面；凭据未导入。";
    }

    public async Task MergeImportedProfileAsync(RemoteProfile imported, RemoteProfile? replace = null)
    {
        if (replace is not null)
        {
            imported.Id = replace.Id;
            imported.GroupId = replace.GroupId;
            imported.CreatedAt = replace.CreatedAt;
            var index = _data.Profiles.FindIndex(p => p.Id == replace.Id);
            _data.Profiles[index] = imported;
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
        Rows.Clear();
        foreach (var profile in _data.Profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var group = _data.Groups.FirstOrDefault(g => g.Id == profile.GroupId)?.Name ?? "未分组";
            Rows.Add(new ProfileRowViewModel(profile, group));
        }
        GroupFilters.Clear();
        GroupFilters.Add(new GroupFilterItem(null, "全部连接", true, _data.Profiles.Count, ""));
        GroupFilters.Add(new GroupFilterItem(null, "未分组", Count: _data.Profiles.Count(p => p.GroupId is null), IconGlyph: ""));
        foreach (var group in _data.Groups.OrderBy(g => g.Name))
        {
            GroupFilters.Add(new GroupFilterItem(group.Id, group.Name, Count: _data.Profiles.Count(p => p.GroupId == group.Id), IconGlyph: ""));
        }
        SelectedGroup = GroupFilters[0];
        SelectedProfile = Rows.FirstOrDefault(r => r.Model.Id == selectId);
        RecountStatuses();
        ProfilesView.Refresh();
    }

    private bool Filter(object item)
    {
        if (item is not ProfileRowViewModel row) return false;
        if (SelectedGroup is { IsAll: false })
        {
            if (SelectedGroup.Id is Guid id && row.Model.GroupId != id) return false;
            if (SelectedGroup.Id is null && row.Model.GroupId is not null) return false;
        }
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        var text = SearchText.Trim();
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
        if (before == after) return;
        if (before == StatusBucket.Online) _onlineCount--;
        else if (before == StatusBucket.Offline) _offlineCount--;
        if (after == StatusBucket.Online) _onlineCount++;
        else if (after == StatusBucket.Offline) _offlineCount++;
        NotifyCounts();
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

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(OnlineCount));
        OnPropertyChanged(nameof(OfflineCount));
    }
}
