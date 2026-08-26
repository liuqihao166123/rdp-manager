using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App;

public partial class MainWindow : Window
{
    private const int WmSettingChange = 0x001A;

    private readonly MainViewModel _viewModel;
    private readonly UpdateReleasePageLauncher _updateReleasePageLauncher = new();
    private bool _initialized;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        App.ApplyWindowTheme(this);
        // 监听系统主题切换（深/浅色），偏好为"跟随系统"时实时应用。
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSettingChange
            && string.Equals(_viewModel.Data.Theme, "System", StringComparison.Ordinal)
            && string.Equals(Marshal.PtrToStringUni(lParam), "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
        {
            App.ApplyThemePreference("System");
        }
        return IntPtr.Zero;
    }

    private async void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await RunAsync(_viewModel.InitializeAsync, "加载配置失败");
        App.ApplyThemePreference(_viewModel.Data.Theme);
        await CheckForUpdatesAndShowAsync(manual: false);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.CancelBackgroundWork();
        base.OnClosed(e);
    }

    private async void NewProfile_OnClick(object sender, RoutedEventArgs e) => await OpenEditorAsync(null);
    private async void EditRow_OnClick(object sender, RoutedEventArgs e) => await OpenEditorAsync((sender as Button)?.Tag as ProfileRowViewModel);

    // ── 卡片入场动画：交错延迟由 ViewModel 计算，这里代码驱动，避免 EventTrigger 内 Binding 无法冻结 ──
    private void Card_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border card || card.DataContext is not ProfileRowViewModel row) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var begin = row.StaggerDelay;
        card.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin, EasingFunction = ease });
        if (card.RenderTransform is TranslateTransform lift)
            lift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(460)) { BeginTime = begin, EasingFunction = ease });
    }

    /// <summary>卡片单击：普通点击单选，Ctrl 点击切换多选；双击直接连接。</summary>
    private async void Card_OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border { DataContext: ProfileRowViewModel row }) return;

        if (e.ClickCount >= 2)
        {
            e.Handled = true;
            await RunAsync(() => _viewModel.ConnectAsync(row), "无法启动远程桌面");
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            row.IsSelected = !row.IsSelected;
        }
        else
        {
            foreach (var other in _viewModel.Rows) other.IsSelected = false;
            row.IsSelected = true;
        }
        _viewModel.SelectedProfile = row.IsSelected ? row : null;
    }

    private async void RefreshRow_OnClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not ProfileRowViewModel row) return;
        await RunAsync(() => _viewModel.RefreshManyAsync([row]), "状态检测失败");
    }

    private async void DeleteRow_OnClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not ProfileRowViewModel row) return;
        if (ThemedMessageBox.Show(this, $"确定删除“{row.Name}”及其应用凭据吗？此操作无法撤销。", "删除远程桌面",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "删除", "取消", destructive: true, primaryGlyph: "") == MessageBoxResult.Yes)
            await RunAsync(() => _viewModel.DeleteProfilesAsync([row]), "删除失败");
    }

    /// <summary>侧栏分组箭头：展开/收起成员预览，不改变当前选中的分组。</summary>
    private void GroupChevron_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GroupFilterItem group }) return;
        // Preview（隧道）阶段标记已处理，ListBoxItem 才不会把该分组一并选中。
        e.Handled = true;
        _viewModel.ToggleGroupExpansion(group);
    }

    /// <summary>点击侧栏展开的成员：切到它所在分组并选中该卡片。</summary>
    private void GroupMember_OnClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not ProfileRowViewModel row) return;
        foreach (var other in _viewModel.Rows) other.IsSelected = false;
        row.IsSelected = true;
        _viewModel.SelectedProfile = row;
    }

    private async Task OpenEditorAsync(ProfileRowViewModel? row)
    {
        var hadCredential = row is not null && await _viewModel.HasCredentialAsync(row.Model.Id);
        var editorVm = new ProfileEditorViewModel(row?.Model, _viewModel.Groups, hadCredential);
        var editor = new ProfileEditorWindow(editorVm) { Owner = this };
        try
        {
            if (editor.ShowDialog() == true)
                await RunAsync(() => _viewModel.SaveProfileAsync(editorVm.Profile, editorVm.SavePassword ? editorVm.TakePassword() : null), "保存失败");
        }
        finally
        {
            // 无论保存还是取消，均清零内存中的密码字符数组
            editorVm.Dispose();
        }
    }

    private async void ConnectRow_OnClick(object sender, RoutedEventArgs e) =>
        await RunAsync(() => _viewModel.ConnectAsync((sender as Button)?.Tag as ProfileRowViewModel), "无法启动远程桌面");
    private async void RefreshAll_OnClick(object sender, RoutedEventArgs e) => await RunAsync(_viewModel.RefreshAllAsync, "状态检测失败");
    private async void RefreshSelected_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedRows();
        if (selected.Count == 0)
        {
            ThemedMessageBox.Show(this, "请先选择至少一个连接。", "刷新所选", primaryText: "知道了");
            return;
        }
        await RunAsync(() => _viewModel.RefreshManyAsync(selected), "状态检测失败");
    }

    private async void DeleteProfile_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedRows();
        if (selected.Count == 0) return;
        var message = selected.Count == 1
            ? $"确定删除“{selected[0].Name}”及其应用凭据吗？此操作无法撤销。"
            : $"确定删除选中的 {selected.Count} 个连接及其应用凭据吗？此操作无法撤销。";
        if (ThemedMessageBox.Show(this, message, "删除远程桌面",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "删除", "取消", destructive: true, primaryGlyph: "\uE74D") == MessageBoxResult.Yes)
            await RunAsync(() => _viewModel.DeleteProfilesAsync(selected), "删除失败");
    }

    private async void ClearCredential_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedRows();
        if (selected.Count == 0) return;
        var message = selected.Count == 1
            ? $"确定清除“{selected[0].Name}”保存的凭据吗？"
            : $"确定清除选中 {selected.Count} 个连接保存的凭据吗？";
        if (ThemedMessageBox.Show(this, message, "清除凭据",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "清除", "取消", destructive: true, primaryGlyph: "\uE72E") == MessageBoxResult.Yes)
            await RunAsync(() => _viewModel.ClearCredentialsAsync(selected), "清除凭据失败");
    }

    private async void AddGroup_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new TextPromptWindow { Owner = this };
        if (dialog.ShowDialog() == true) await RunAsync(() => _viewModel.AddGroupAsync(dialog.Value), "创建分组失败");
    }

    private async void DeleteGroup_OnClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedGroup?.Id is null)
        {
            ThemedMessageBox.Show(this, "请选择一个自定义分组。", "删除分组", primaryText: "知道了");
            return;
        }
        if (ThemedMessageBox.Show(this, "删除分组后，其中的连接会移至“未分组”。", "删除分组",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "删除分组", "取消", destructive: true, primaryGlyph: "\uE74D") == MessageBoxResult.Yes)
            await RunAsync(_viewModel.DeleteSelectedGroupAsync, "删除分组失败");
    }

    private async void ToggleTheme_OnClick(object sender, RoutedEventArgs e)
    {
        var next = _viewModel.Data.Theme switch
        {
            "Dark" => "Light",
            "Light" => "System",
            _ => App.IsDark ? "Light" : "Dark"
        };
        await RunAsync(async () =>
        {
            await _viewModel.SetThemeAsync(next);
            App.ApplyThemePreference(next);
        }, "切换主题失败");
    }

    private async void ToggleAutoRefresh_OnClick(object sender, RoutedEventArgs e) => await RunAsync(_viewModel.ToggleAutoRefreshAsync, "切换自动刷新失败");

    private async void CheckForUpdates_OnClick(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAndShowAsync(manual: true);

    private async Task CheckForUpdatesAndShowAsync(bool manual)
    {
        UpdateInfo? info;
        try
        {
            info = await _viewModel.CheckForUpdatesAsync(manual);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (!manual) return;
            _viewModel.Notice = $"检查更新失败：{ex.Message}";
            ThemedMessageBox.Show(this, ex.Message, "检查更新失败", image: MessageBoxImage.Error,
                primaryText: "关闭", primaryGlyph: "");
            return;
        }

        if (info is null) return;

        var updateWindow = new UpdateWindow(info, _viewModel.CurrentVersionText) { Owner = this };
        updateWindow.ShowDialog();

        switch (updateWindow.Action)
        {
            case UpdateWindowAction.IgnoreVersion:
                await RunAsync(() => _viewModel.IgnoreUpdateAsync(info), "忽略版本失败");
                break;
            case UpdateWindowAction.OpenReleasePage:
                await RunAsync(() =>
                {
                    _updateReleasePageLauncher.Open(info.ReleasePage);
                    return Task.CompletedTask;
                }, "打开发布页失败");
                break;
            case UpdateWindowAction.Later:
                break;
            default:
                await RunAsync(
                    () => Task.FromException(new InvalidOperationException($"未知的更新窗口操作：{updateWindow.Action}")),
                    "处理更新操作失败");
                break;
        }
    }

    private async void Import_OnClick(object sender, RoutedEventArgs e)
    {
        var choice = ThemedMessageBox.Show(this, "请选择要导入的数据类型。密码不会从文件中导入。", "导入",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            "导入 RDP", "恢复 JSON", "取消", "\uE896", "\uE8B7");
        if (choice == MessageBoxResult.Yes) await ImportRdpAsync();
        else if (choice == MessageBoxResult.No) await ImportJsonAsync();
    }

    private async Task ImportJsonAsync()
    {
        var dialog = new OpenFileDialog { Title = "选择 JSON 备份", Filter = "RDP 管理器备份 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        if (ThemedMessageBox.Show(this, "恢复备份将替换当前全部连接与分组，且不会导入密码。", "恢复 JSON 备份",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "替换并恢复", "取消", destructive: true) != MessageBoxResult.Yes) return;
        await RunAsync(async () => await _viewModel.ReplaceDataAsync(await _viewModel.ImportJsonAsync(dialog.FileName)), "导入 JSON 失败");
    }

    private async Task ImportRdpAsync()
    {
        var dialog = new OpenFileDialog { Title = "选择 RDP 文件", Filter = "远程桌面文件 (*.rdp)|*.rdp", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        await RunAsync(async () =>
        {
            var imported = await _viewModel.ImportRdpAsync(dialog.FileNames);
            var directImports = new List<RemoteProfile>();
            var conflicts = new List<ImportConflictItem>();
            foreach (var profile in imported)
            {
                var conflict = _viewModel.FindConflict(profile);
                if (conflict is null) directImports.Add(profile);
                else conflicts.Add(new ImportConflictItem { Imported = profile, Existing = conflict });
            }

            if (conflicts.Count > 0)
            {
                var conflictWindow = new ImportConflictWindow(conflicts) { Owner = this };
                if (conflictWindow.ShowDialog() != true) return;
            }

            var added = 0;
            var skipped = 0;
            // C4: 收集全部待合并的 profile，最后一次性保存，避免 O(n) 次磁盘写入和列表重建
            var toMerge = new List<(RemoteProfile imported, RemoteProfile? replace)>();
            foreach (var profile in directImports)
                toMerge.Add((profile, null));
            foreach (var conflict in conflicts)
            {
                if (conflict.Action == ImportConflictWindow.SkipAction) { skipped++; continue; }
                var replace = conflict.Action == ImportConflictWindow.ReplaceAction ? conflict.Existing : null;
                toMerge.Add((conflict.Imported, replace));
            }
            await _viewModel.MergeImportedProfilesBatchAsync(toMerge);
            added = toMerge.Count;
            _viewModel.Notice = $"RDP 导入完成：处理 {added} 个，跳过 {skipped} 个。";
        }, "导入 RDP 失败");
    }

    private async void Export_OnClick(object sender, RoutedEventArgs e)
    {
        var choice = ThemedMessageBox.Show(this, "请选择导出格式。所有导出文件均不包含密码。", "导出",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            "导出 RDP", "备份 JSON", "取消", "\uE898", "\uE74E");
        if (choice == MessageBoxResult.Yes) await ExportRdpAsync();
        else if (choice == MessageBoxResult.No) await ExportJsonAsync();
    }

    private async Task ExportJsonAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "保存 JSON 备份",
            Filter = "RDP 管理器备份 (*.json)|*.json",
            FileName = $"RDP管理器备份-{DateTime.Now:yyyyMMdd}.json"
        };
        if (dialog.ShowDialog(this) == true) await RunAsync(() => _viewModel.ExportJsonAsync(dialog.FileName), "导出 JSON 失败");
    }

    private async Task ExportRdpAsync()
    {
        var selected = GetSelectedRows().ToList();
        if (selected.Count == 0 && _viewModel.SelectedProfile is not null) selected.Add(_viewModel.SelectedProfile);
        if (selected.Count == 0)
        {
            ThemedMessageBox.Show(this, "请先选择至少一个连接。", "导出 RDP", primaryText: "知道了");
            return;
        }
        var dialog = new OpenFolderDialog { Title = "选择 RDP 文件导出目录", Multiselect = false };
        if (dialog.ShowDialog(this) == true)
        {
            await RunAsync(() => _viewModel.ExportRdpAsync(dialog.FolderName, selected.Select(r => r.Model)), "导出 RDP 失败");
            _viewModel.Notice = $"已导出 {selected.Count} 个 RDP 文件。";
        }
    }

    /// <summary>当前多选的卡片；没有多选时回退到单个选中项。</summary>
    private IReadOnlyList<ProfileRowViewModel> GetSelectedRows()
    {
        var selected = _viewModel.Rows.Where(r => r.IsSelected).DistinctBy(r => r.Model.Id).ToList();
        if (selected.Count == 0 && _viewModel.SelectedProfile is not null) selected.Add(_viewModel.SelectedProfile);
        return selected;
    }

    private async void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.N && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; await OpenEditorAsync(null); }
        else if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; SearchInput.Focus(); SearchInput.SelectAll(); }
        else if (e.Key == Key.F5) { e.Handled = true; await RunAsync(_viewModel.RefreshAllAsync, "状态检测失败"); }
        else if (e.Key == Key.Delete && _viewModel.SelectedProfile is not null) { e.Handled = true; DeleteProfile_OnClick(sender, e); }
        else if (e.Key == Key.Enter && _viewModel.SelectedProfile is not null && !SearchInput.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await RunAsync(() => _viewModel.ConnectAsync(), "无法启动远程桌面");
        }
    }

    private async Task RunAsync(Func<Task> action, string title)
    {
        try { await action(); }
        catch (Exception ex)
        {
            _viewModel.Notice = $"{title}：{ex.Message}";
            ThemedMessageBox.Show(this, ex.Message, title, image: MessageBoxImage.Error, primaryText: "关闭", primaryGlyph: "\uE711");
        }
    }
}
