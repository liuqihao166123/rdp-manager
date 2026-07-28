using RemoteDesktopManager.Infrastructure.Security;

namespace RemoteDesktopManager.Tests;

public sealed class WindowsCredentialServiceTests
{
    [Fact]
    public async Task CredentialLifecycle_IsolatedTargetCanBeCreatedAndDeleted()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new WindowsCredentialService();
        var id = Guid.NewGuid();
        try
        {
            await service.SaveAsync(id, "test-user", "temporary-test-secret".ToCharArray());
            Assert.True(await service.ExistsAsync(id));
            Assert.True(await service.ActivateForEndpointAsync(id, $"invalid-{id:N}.local", 3389));
        }
        finally
        {
            await service.ClearAsync(id, $"invalid-{id:N}.local", 3389);
        }
        Assert.False(await service.ExistsAsync(id));
    }

    [Fact]
    public void IsSupported_ReflectsCurrentOperatingSystem()
    {
        var service = new WindowsCredentialService();
        Assert.Equal(OperatingSystem.IsWindows(), service.IsSupported);
    }

    [Fact]
    public async Task ActivateForEndpointAsync_ReturnsFalse_WhenNoSavedCredential()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new WindowsCredentialService();
        var id = Guid.NewGuid();

        // 从未保存过应用凭据，激活端点应返回 false 且不写入任何 TERMSRV 目标。
        Assert.False(await service.ActivateForEndpointAsync(id, $"missing-{id:N}.local", 3389));
    }

    [Fact]
    public async Task RevokeEndpointAsync_DoesNotThrow_WhenEndpointCredentialMissing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new WindowsCredentialService();
        var id = Guid.NewGuid();

        // 端点凭据不存在时撤销应当静默返回，不抛异常。
        await service.RevokeEndpointAsync(id, $"missing-{id:N}.local", 3389);
    }

    [Fact]
    public async Task ClearAsync_DoesNotThrow_WhenNothingToClear()
    {
        if (!OperatingSystem.IsWindows()) return;
        var service = new WindowsCredentialService();
        var id = Guid.NewGuid();

        // 既无应用凭据也无端点凭据时清理应当静默返回。
        await service.ClearAsync(id, $"missing-{id:N}.local", 3389);
        Assert.False(await service.ExistsAsync(id));
    }
}
