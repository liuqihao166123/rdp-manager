using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _initialized;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private async void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await RunAsync(_viewModel.InitializeAsync, "加载配置失败");
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.CancelBackgroundWork();
        base.OnClosed(e);
    }

    private async void NewProfile_OnClick(object sender, RoutedEventArgs e) => await OpenEditorAsync(null);
    private async void EditRow_OnClick(object sender, RoutedEventArgs e) => await OpenEditorAsync((sender as Button)?.Tag as ProfileRowViewModel);
    private async void ProfilesGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedProfile is not null) await RunAsync(() => _viewModel.ConnectAsync(), "无法启动远程桌面");
    }

    private async Task OpenEditorAsync(ProfileRowViewModel? row)
    {
        var hadCredential = row is not null && await _viewModel.HasCredentialAsync(row.Model.Id);
        var editorVm = new ProfileEditorViewModel(row?.Model, _viewModel.Groups, hadCredential);
        var editor = new ProfileEditorWindow(editorVm) { Owner = this };
        if (editor.ShowDialog() == true)
            await RunAsync(() => _viewModel.SaveProfileAsync(editorVm.Profile, editorVm.SavePassword ? editorVm.Password : null), "保存失败");
    }

    private async void ConnectRow_OnClick(object sender, RoutedEventArgs e) =>
        await RunAsync(() => _viewModel.ConnectAsync((sender as Button)?.Tag as ProfileRowViewModel), "无法启动远程桌面");
    private async void RefreshAll_OnClick(object sender, RoutedEventArgs e) => await RunAsync(_viewModel.RefreshAllAsync, "状态检测失败");
    private async void RefreshSelected_OnClick(object sender, RoutedEventArgs e) => await RunAsync(() => _viewModel.RefreshOneAsync(), "状态检测失败");

    private async void DeleteProfile_OnClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile is null) return;
        if (ThemedMessageBox.Show(this, $"确定删除“{_viewModel.SelectedProfile.Name}”及其应用凭据吗？此操作无法撤销。", "删除远程桌面",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "删除", "取消", destructive: true, primaryGlyph: "\uE74D") == MessageBoxResult.Yes)
            await RunAsync(_viewModel.DeleteSelectedAsync, "删除失败");
    }

    private async void ClearCredential_OnClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedProfile is null) return;
        if (ThemedMessageBox.Show(this, $"确定清除“{_viewModel.SelectedProfile.Name}”保存的凭据吗？", "清除凭据",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, "清除", "取消", destructive: true, primaryGlyph: "\uE72E") == MessageBoxResult.Yes)
            await RunAsync(() => _viewModel.ClearCredentialAsync(_viewModel.SelectedProfile.Model), "清除凭据失败");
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

    private void ToggleTheme_OnClick(object sender, RoutedEventArgs e) => App.ApplyTheme(!App.IsDark);

    private async void ToggleAutoRefresh_OnClick(object sender, RoutedEventArgs e) => await RunAsync(_viewModel.ToggleAutoRefreshAsync, "切换自动刷新失败");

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
            ImportConflictAction? applyToAll = null;
            var added = 0;
            foreach (var profile in imported)
            {
                var conflict = _viewModel.FindConflict(profile);
                var action = conflict is null ? ImportConflictAction.KeepCopy : applyToAll ?? AskConflict(profile, conflict);
                if (conflict is not null && applyToAll is null)
                {
                    var apply = ThemedMessageBox.Show(this, "后续冲突也使用本次选择吗？", "批量应用",
                        MessageBoxButton.YesNo, MessageBoxImage.Question, "应用到后续", "仅本次");
                    if (apply == MessageBoxResult.Yes) applyToAll = action;
                }
                if (action == ImportConflictAction.Skip) continue;
                await _viewModel.MergeImportedProfileAsync(profile, action == ImportConflictAction.Replace ? conflict : null);
                added++;
            }
            _viewModel.Notice = $"RDP 导入完成：处理 {added} 个，跳过 {imported.Count - added} 个。";
        }, "导入 RDP 失败");
    }

    private ImportConflictAction AskConflict(RemoteProfile imported, RemoteProfile existing)
    {
        var result = ThemedMessageBox.Show(this,
            $"“{imported.Name}”与现有“{existing.Name}”使用相同地址和账号。请选择处理方式。",
            "导入冲突", MessageBoxButton.YesNoCancel, MessageBoxImage.Question,
            "覆盖现有", "保留副本", "跳过", "\uE74E", "\uE8C8");
        return result switch
        {
            MessageBoxResult.Yes => ImportConflictAction.Replace,
            MessageBoxResult.No => ImportConflictAction.KeepCopy,
            _ => ImportConflictAction.Skip
        };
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
            Title = "保存 JSON 备份", Filter = "RDP 管理器备份 (*.json)|*.json", FileName = $"RDP管理器备份-{DateTime.Now:yyyyMMdd}.json"
        };
        if (dialog.ShowDialog(this) == true) await RunAsync(() => _viewModel.ExportJsonAsync(dialog.FileName), "导出 JSON 失败");
    }

    private async Task ExportRdpAsync()
    {
        var selected = ProfilesGrid.SelectedItems.Cast<ProfileRowViewModel>().ToList();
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

    private async void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.N && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; await OpenEditorAsync(null); }
        else if (e.Key == Key.F && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { e.Handled = true; SearchInput.Focus(); SearchInput.SelectAll(); }
        else if (e.Key == Key.F5) { e.Handled = true; await RunAsync(_viewModel.RefreshAllAsync, "状态检测失败"); }
        else if (e.Key == Key.Delete && _viewModel.SelectedProfile is not null) { e.Handled = true; DeleteProfile_OnClick(sender, e); }
        else if (e.Key == Key.Enter && ProfilesGrid.IsKeyboardFocusWithin && _viewModel.SelectedProfile is not null) { e.Handled = true; await RunAsync(() => _viewModel.ConnectAsync(), "无法启动远程桌面"); }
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

    private enum ImportConflictAction { Replace, KeepCopy, Skip }
}
