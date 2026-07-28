namespace RemoteDesktopManager.Core.Models;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed
}

public sealed record UpdateInfo(
    Version Version,
    string Title,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    Uri ReleasePage)
{
    public string VersionText => Version.Revision > 0 ? Version.ToString(4) : Version.ToString(3);
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    UpdateInfo? Update = null,
    string? ErrorMessage = null)
{
    public static UpdateCheckResult Current() => new(UpdateCheckStatus.UpToDate);
    public static UpdateCheckResult Available(UpdateInfo update) => new(UpdateCheckStatus.UpdateAvailable, update);
    public static UpdateCheckResult Failure(string message) => new(UpdateCheckStatus.Failed, ErrorMessage: message);
}
