using System.Diagnostics;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Infrastructure.Rdp;

public interface IProcessRunner
{
    Process? Start(ProcessStartInfo startInfo);
}

public sealed class ProcessRunner : IProcessRunner
{
    public Process? Start(ProcessStartInfo startInfo) => Process.Start(startInfo);
}

public sealed class RdpConnectionLauncher(IRdpFileCodec codec, ICredentialService credentials, IProcessRunner processRunner) : IRdpConnectionLauncher
{
    public async Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default)
    {
        await credentials.ActivateForEndpointAsync(profile.Id, profile.Host, profile.Port);
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteDesktopManager", "Temp");
        Directory.CreateDirectory(directory);
        CleanupOldFiles(directory);
        var path = Path.Combine(directory, $"{profile.Id:N}-{Guid.NewGuid():N}.rdp");
        await File.WriteAllTextAsync(path, codec.Serialize(profile), new System.Text.UnicodeEncoding(false, true), cancellationToken);

        var info = new ProcessStartInfo
        {
            FileName = "mstsc.exe",
            UseShellExecute = false,
            Arguments = $"\"{path}\"{(profile.Options.AdminSession ? " /admin" : string.Empty)}"
        };
        try
        {
            var process = processRunner.Start(info) ?? throw new InvalidOperationException("无法启动远程桌面连接。");
            _ = CleanupWhenExitedAsync(process, path, profile.Id, profile.Host, profile.Port);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private async Task CleanupWhenExitedAsync(Process process, string path, Guid profileId, string host, int port)
    {
        try
        {
            await process.WaitForExitAsync();
            await Task.Delay(1000);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { /* 下次启动时清理 */ }
        finally { process.Dispose(); }

        // 连接结束后撤销为免密登录临时写入的 TERMSRV 凭据，不让密码等价物长期驻留凭据管理器。
        // 应用自有的凭据副本保留，下次连接会重新激活。
        try { await credentials.RevokeEndpointAsync(profileId, host, port); }
        catch { /* 端点凭据可能已被清理或用户已删除，忽略 */ }
    }

    private static void CleanupOldFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.rdp"))
        {
            try
            {
                if (File.GetCreationTimeUtc(file) < DateTime.UtcNow.AddDays(-1)) File.Delete(file);
            }
            catch { }
        }
    }
}
