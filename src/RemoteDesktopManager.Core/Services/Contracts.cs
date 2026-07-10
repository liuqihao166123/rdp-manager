using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Core.Services;

public interface IProfileStore
{
    Task<AppData> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppData data, CancellationToken cancellationToken = default);
}

public interface IStatusProbe
{
    Task<StatusSnapshot> ProbeAsync(string host, int port, CancellationToken cancellationToken = default);
}

public interface ICredentialService
{
    bool IsSupported { get; }
    Task<bool> ExistsAsync(Guid profileId);
    Task SaveAsync(Guid profileId, string username, string password);
    Task ClearAsync(Guid profileId, string host, int port);
    Task<bool> ActivateForEndpointAsync(Guid profileId, string host, int port);
}

public interface IRdpConnectionLauncher
{
    Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default);
}

public interface IRdpFileCodec
{
    RemoteProfile Parse(string text, string? suggestedName = null);
    string Serialize(RemoteProfile profile);
}
