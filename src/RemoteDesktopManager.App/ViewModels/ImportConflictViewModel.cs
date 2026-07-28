using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.App.ViewModels;

/// <summary>
/// E3: 冲突解决业务逻辑从 ImportConflictWindow code-behind 中提取为 ViewModel，使其可独立测试。
/// </summary>
public sealed partial class ImportConflictViewModel : ObservableObject
{
    public const string ReplaceAction = "覆盖现有";
    public const string KeepCopyAction = "保留副本";
    public const string SkipAction = "跳过";

    public IReadOnlyList<string> Actions { get; } = [ReplaceAction, KeepCopyAction, SkipAction];
    public ObservableCollection<ImportConflictItem> Items { get; }

    public ImportConflictViewModel(IEnumerable<ImportConflictItem> items)
    {
        Items = new ObservableCollection<ImportConflictItem>(items);
    }

    [RelayCommand]
    public void ApplyReplace() => SetAll(ReplaceAction);

    [RelayCommand]
    public void ApplyKeepCopy() => SetAll(KeepCopyAction);

    [RelayCommand]
    public void ApplySkip() => SetAll(SkipAction);

    public void SetAll(string action)
    {
        foreach (var item in Items)
            item.Action = action;
    }
}

public sealed class ImportConflictItem : ObservableObject
{
    private string _action = ImportConflictViewModel.KeepCopyAction;

    public required RemoteProfile Imported { get; init; }
    public required RemoteProfile Existing { get; init; }
    public string Action { get => _action; set => SetProperty(ref _action, value); }
    public string ImportedName => Imported.Name;
    public string ExistingName => Existing.Name;
    public string Endpoint => EndpointFormatter.Format(Imported.Host, Imported.Port);
}
