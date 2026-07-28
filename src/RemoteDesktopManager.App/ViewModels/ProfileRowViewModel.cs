using CommunityToolkit.Mvvm.ComponentModel;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.App.ViewModels;

public sealed class ProfileRowViewModel(RemoteProfile model, string groupName) : ObservableObject
{
    private StatusSnapshot _snapshot = new(OnlineStatus.Unknown);
    public RemoteProfile Model { get; } = model;
    public string Name => Model.Name;
    public string Endpoint => EndpointFormatter.Format(Model.Host, Model.Port);
    public string Username => string.IsNullOrWhiteSpace(Model.Username) ? "—" : Model.Username;
    public string GroupName { get; } = groupName;
    public string Tags => Model.Tags.Count == 0 ? "—" : string.Join(" · ", Model.Tags);
    public OnlineStatus Status => _snapshot.Status;
    public string StatusMessage => _snapshot.Message ?? "尚未检测";
    public string CheckedAt => _snapshot.CheckedAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
    /// <summary>当前完整状态快照；RebuildRows 重建行时用于恢复显示状态。</summary>
    public StatusSnapshot Snapshot => _snapshot;

    public void SetStatus(StatusSnapshot snapshot)
    {
        _snapshot = snapshot;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(CheckedAt));
    }
}
