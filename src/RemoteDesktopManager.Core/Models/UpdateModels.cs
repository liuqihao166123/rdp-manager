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
    public string VersionText => Version.Revision > 0
        ? Version.ToString(4)
        : Version.Build >= 0
            ? Version.ToString(3)
            : Version.ToString(2);
}

public sealed record class UpdateCheckResult
{
    private UpdateCheckResult(UpdateCheckStatus status, UpdateInfo? update = null, string? errorMessage = null)
    {
        Status = status;
        Update = update;
        ErrorMessage = errorMessage;
    }

    public UpdateCheckStatus Status { get; }
    public UpdateInfo? Update { get; }
    public string? ErrorMessage { get; }

    public static UpdateCheckResult Current() => new(UpdateCheckStatus.UpToDate);

    public static UpdateCheckResult Available(UpdateInfo update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return new(UpdateCheckStatus.UpdateAvailable, update);
    }

    public static UpdateCheckResult Failure(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new(UpdateCheckStatus.Failed, errorMessage: message);
    }
}
