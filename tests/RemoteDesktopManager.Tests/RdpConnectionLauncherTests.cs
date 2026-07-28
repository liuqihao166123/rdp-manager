using System.Diagnostics;
using System.IO;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Infrastructure.Rdp;

namespace RemoteDesktopManager.Tests;

public sealed class RdpConnectionLauncherTests
{
    // 用一个立即退出的真实进程驱动启动流程，验证进程退出后临时 .rdp 被删除且端点凭据被撤销。
    private sealed class ImmediateExitRunner : IProcessRunner
    {
        public Process? Start(ProcessStartInfo _) =>
            Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true });
    }

    private sealed class ThrowingRunner : IProcessRunner
    {
        public Process? Start(ProcessStartInfo _) => throw new InvalidOperationException("start failed");
    }

    [Fact]
    public async Task Launch_AfterExit_DeletesTempFileAndRevokesEndpointCredential()
    {
        if (!OperatingSystem.IsWindows()) return;

        var credentials = new FakeCredentialService { HasAppCredential = true };
        var launcher = new RdpConnectionLauncher(new RdpFileCodec(), credentials, new ImmediateExitRunner());
        var profile = new RemoteProfile { Name = "测试", Host = "example.invalid", Port = 3389 };

        await launcher.LaunchAsync(profile);

        // 连接前应激活凭据。
        Assert.Contains(credentials.Activations, a => a.Id == profile.Id && a.Host == profile.Host);

        // 退出后清理是后台任务（进程退出 + 1 秒延迟），轮询等待撤销发生。
        var revoked = await WaitUntilAsync(() => credentials.Revocations.Count > 0, TimeSpan.FromSeconds(10));
        Assert.True(revoked, "连接结束后应撤销临时端点凭据。");
        Assert.Contains(credentials.Revocations, r => r.Id == profile.Id && r.Host == profile.Host && r.Port == profile.Port);

        var tempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteDesktopManager", "Temp");
        Assert.Empty(Directory.EnumerateFiles(tempDir, $"{profile.Id:N}-*.rdp"));
    }

    [Fact]
    public async Task Launch_WhenProcessStartFails_RevokesEndpointCredentialAndDeletesTempFile()
    {
        var credentials = new FakeCredentialService { HasAppCredential = true };
        var launcher = new RdpConnectionLauncher(new RdpFileCodec(), credentials, new ThrowingRunner());
        var profile = new RemoteProfile { Name = "测试", Host = "example.invalid", Port = 3389 };

        await Assert.ThrowsAsync<InvalidOperationException>(() => launcher.LaunchAsync(profile));

        Assert.Contains(credentials.Activations, a => a.Id == profile.Id && a.Host == profile.Host);
        Assert.Contains(credentials.Revocations, r => r.Id == profile.Id && r.Host == profile.Host && r.Port == profile.Port);
        var tempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteDesktopManager", "Temp");
        if (Directory.Exists(tempDir))
            Assert.Empty(Directory.EnumerateFiles(tempDir, $"{profile.Id:N}-*.rdp"));
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }
}
