using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RemoteDesktopManager.App.ViewModels;

/// <summary>
/// 侧栏的一个分组筛选项。<see cref="IsAll"/> 为 true 表示"全部连接"，
/// <see cref="Id"/> 为 null 且 <see cref="IsAll"/> 为 false 表示"未分组"。
/// 这里是可变的 ObservableObject（而非 record），因为 <see cref="IsExpanded"/> 需要通知 UI，
/// 且 SelectedGroup 的绑定依赖引用相等而不是值相等。
/// </summary>
public sealed class GroupFilterItem(
    Guid? id,
    string name,
    bool isAll = false,
    int count = 0,
    int onlineCount = 0,
    string accentKey = "AccentBrush") : ObservableObject
{
    private bool _isExpanded;
    private int _onlineCount = onlineCount;

    public Guid? Id { get; } = id;
    public string Name { get; } = name;
    public bool IsAll { get; } = isAll;
    public int Count { get; } = count;

    /// <summary>该分组下在线的主机数；状态探测完成后由 MainViewModel 回填。</summary>
    public int OnlineCount
    {
        get => _onlineCount;
        set
        {
            if (SetProperty(ref _onlineCount, value)) OnPropertyChanged(nameof(CountText));
        }
    }

    /// <summary>侧栏圆点用的资源键，让每个分组有稳定的识别色。</summary>
    public string AccentKey { get; } = accentKey;

    /// <summary>展开时在该分组行下方显示的成员，由 MainViewModel 填充。</summary>
    public ObservableCollection<ProfileRowViewModel> Members { get; } = [];

    /// <summary>侧栏计数徽标文案，形如 "3/5"（在线/总数）。</summary>
    public string CountText => $"{OnlineCount}/{Count}";

    /// <summary>只有真实分组（含"未分组"）能展开查看成员；"全部连接"不展开。</summary>
    public bool CanExpand => !IsAll && Count > 0;

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public override string ToString() => Name;
}
