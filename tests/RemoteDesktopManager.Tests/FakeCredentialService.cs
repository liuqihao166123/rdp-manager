using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Tests;

// 记录调用的伪凭据服务，用于验证连接结束后端点凭据被撤销。
public sealed class FakeCredentialService : ICredentialService
{
    public bool IsSupported => true;
    public bool HasAppCredential { get; set; }
    public List<(Guid Id, string Host, int Port)> Activations { get; } = [];
    public List<(Guid Id, string Host, int Port)> Revocations { get; } = [];
    public List<(Guid Id, string Host, int Port)> Clears { get; } = [];

    public Task<bool> ExistsAsync(Guid profileId) => Task.FromResult(HasAppCredential);
    public Task SaveAsync(Guid profileId, string username, string password) => Task.CompletedTask;

    public Task<bool> ActivateForEndpointAsync(Guid profileId, string host, int port)
    {
        Activations.Add((profileId, host, port));
        return Task.FromResult(HasAppCredential);
    }

    public Task RevokeEndpointAsync(Guid profileId, string host, int port)
    {
        Revocations.Add((profileId, host, port));
        return Task.CompletedTask;
    }

    public Task ClearAsync(Guid profileId, string host, int port)
    {
        Clears.Add((profileId, host, port));
        return Task.CompletedTask;
    }
}
