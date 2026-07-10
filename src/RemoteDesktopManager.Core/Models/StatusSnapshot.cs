namespace RemoteDesktopManager.Core.Models;

public enum OnlineStatus
{
    Unknown,
    Checking,
    Online,
    Offline,
    Error
}

public sealed record StatusSnapshot(
    OnlineStatus Status,
    DateTimeOffset? CheckedAt = null,
    string? Message = null,
    TimeSpan? Latency = null);
