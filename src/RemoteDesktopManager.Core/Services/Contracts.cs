using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Core.Services;

public interface IProfileStore
{
    Task<AppData> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppData data, CancellationToken cancellationToken = default);

    /// <summary>最近一次 <see cref="LoadAsync"/> 若从损坏文件中恢复，则为面向用户的提示，否则为 null。</summary>
    string? LastRecoveryNotice { get; }
}

public interface IStatusProbe
{
    Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default);
}

public interface ICredentialService
{
    bool IsSupported { get; }
    Task<bool> ExistsAsync(Guid profileId);
    Task SaveAsync(Guid profileId, string username, char[] password);
    Task ClearAsync(Guid profileId, string host, int port);
    Task<bool> ActivateForEndpointAsync(Guid profileId, string host, int port);

    /// <summary>撤销为某端点临时写入的 <c>TERMSRV/</c> 凭据（连接结束后调用），但保留应用自有的凭据副本。</summary>
    Task RevokeEndpointAsync(Guid profileId, string host, int port);
}

public interface IRdpConnectionLauncher
{
    Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    /// 应用启动时调用，清理上次崩溃或提前退出后残留的 TERMSRV/ 临时凭据。
    /// </summary>
    Task CleanupOrphanedCredentialsAsync();
}

public interface IRdpFileCodec
{
    RemoteProfile Parse(string text, string? suggestedName = null);
    string Serialize(RemoteProfile profile);
}

public interface IUpdateService
{
    Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion, CancellationToken cancellationToken = default);
}

public interface IDataExchangeService
{
    Task ExportJsonAsync(string path, AppData data, CancellationToken cancellationToken = default);
    Task<AppData> ImportJsonAsync(string path, CancellationToken cancellationToken = default);
    Task<List<RemoteProfile>> ImportRdpAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
    Task ExportRdpAsync(string directory, IEnumerable<RemoteProfile> profiles, CancellationToken cancellationToken = default);
}
