using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.App.ViewModels;

public sealed class ProfileRowViewModel(RemoteProfile model, string groupName) : ObservableObject
{
    private StatusSnapshot _snapshot = new(OnlineStatus.Unknown);
    private bool _isSelected;

    public RemoteProfile Model { get; } = model;
    public string Name => Model.Name;
    public string Endpoint => EndpointFormatter.Format(Model.Host, Model.Port);
    public string Username => string.IsNullOrWhiteSpace(Model.Username) ? "—" : Model.Username;
    public string GroupName { get; } = groupName;
    public string Tags => Model.Tags.Count == 0 ? "—" : string.Join(" · ", Model.Tags);

    /// <summary>卡片网格的标签展示：每个 Tag 独立绑定，而不是拼成单行字符串。</summary>
    public IReadOnlyList<string> TagList => Model.Tags;

    public OnlineStatus Status => _snapshot.Status;
    public string StatusMessage => _snapshot.Message ?? "尚未检测";
    public string CheckedAt => _snapshot.CheckedAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—";

    /// <summary>当前完整状态快照；RebuildRows 重建行时用于恢复显示状态。</summary>
    public StatusSnapshot Snapshot => _snapshot;

    /// <summary>多选状态：用户按 Ctrl/Shift 点击卡片时切换，底部操作按钮根据此属性筛出选中集合。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>卡片入场动画的交错延迟，由 MainViewModel 在过滤后动态赋值。</summary>
    public TimeSpan StaggerDelay { get; set; }

    public void SetStatus(StatusSnapshot snapshot)
    {
        _snapshot = snapshot;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(CheckedAt));
    }
}
