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
            await service.SaveAsync(id, "test-user", "temporary-test-secret");
            Assert.True(await service.ExistsAsync(id));
            Assert.True(await service.ActivateForEndpointAsync(id, $"invalid-{id:N}.local", 3389));
        }
        finally
        {
            await service.ClearAsync(id, $"invalid-{id:N}.local", 3389);
        }
        Assert.False(await service.ExistsAsync(id));
    }
}
