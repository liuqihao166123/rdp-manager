using System.Diagnostics;
using System.Text.Json;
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
    // D2: 仅在本类内可见，用于持久化待撤销凭据记录。
    private sealed record PendingRevocationEntry(Guid ProfileId, string Host, int Port);
    private static readonly string TempDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteDesktopManager", "Temp");

    private static readonly string PendingRevocationsPath = Path.Combine(TempDirectory, "pending-revocations.json");
    private static readonly SemaphoreSlim _fileLock = new(1, 1);

    /// <summary>
    /// D2: 应用启动时调用，清理上次进程退出后遗留的全部临时 .rdp 文件。
    /// 在正常退出流程中这些文件由 CleanupWhenExitedAsync 负责删除；此方法处理崩溃场景。
    /// </summary>
    public static void CleanupOrphanedTempFiles()
    {
        if (!Directory.Exists(TempDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(TempDirectory, "*.rdp"))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { /* 文件被占用，跳过 */ }
        }
    }

    /// <summary>
    /// D2: 应用启动时调用，清理上次崩溃或提前退出后残留的 TERMSRV/ 临时凭据。
    /// 在正常退出流程中由 CleanupWhenExitedAsync 在 mstsc 退出后负责撤销；此方法处理崩溃场景。
    /// </summary>
    public async Task CleanupOrphanedCredentialsAsync()
    {
        await _fileLock.WaitAsync();
        List<PendingRevocationEntry> entries;
        try { entries = await ReadPendingEntriesAsync(); }
        finally { _fileLock.Release(); }

        if (entries.Count == 0) return;
        foreach (var e in entries)
        {
            try { await credentials.RevokeEndpointAsync(e.ProfileId, e.Host, e.Port); }
            catch { /* 尽力清理，端点凭据可能已不存在 */ }
        }
        await _fileLock.WaitAsync();
        try { await WritePendingEntriesAsync([]); }
        finally { _fileLock.Release(); }
    }

    public async Task LaunchAsync(RemoteProfile profile, CancellationToken cancellationToken = default)
    {
        await credentials.ActivateForEndpointAsync(profile.Id, profile.Host, profile.Port);
        // D2: 先写入待撤销记录，再启动 mstsc；崩溃时下次启动可通过 CleanupOrphanedCredentialsAsync 补偿撤销。
        await AddPendingRevocationAsync(profile.Id, profile.Host, profile.Port);
        string? path = null;
        try
        {
            Directory.CreateDirectory(TempDirectory);
            path = Path.Combine(TempDirectory, $"{profile.Id:N}-{Guid.NewGuid():N}.rdp");
            await File.WriteAllTextAsync(path, codec.Serialize(profile), new System.Text.UnicodeEncoding(false, true), cancellationToken);

            var info = new ProcessStartInfo
            {
                FileName = "mstsc.exe",
                UseShellExecute = false,
                Arguments = $"\"{path}\"{(profile.Options.AdminSession ? " /admin" : string.Empty)}"
            };
            cancellationToken.ThrowIfCancellationRequested();
            var process = processRunner.Start(info) ?? throw new InvalidOperationException("无法启动远程桌面连接。");
            _ = CleanupWhenExitedAsync(process, path, profile.Id, profile.Host, profile.Port);
        }
        catch
        {
            if (path is not null && File.Exists(path)) File.Delete(path);
            try
            {
                await credentials.RevokeEndpointAsync(profile.Id, profile.Host, profile.Port);
                await RemovePendingRevocationAsync(profile.Id, profile.Host, profile.Port);
            }
            catch { /* 启动失败清理尽力而为，保留原始失败原因 */ }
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
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { /* 文件可能被占用，下次启动时清理 */ }
        finally { process.Dispose(); }

        // 连接结束后撤销为免密登录临时写入的 TERMSRV 凭据，不让密码等价物长期驻留凭据管理器。
        // 应用自有的凭据副本保留，下次连接会重新激活。
        try { await credentials.RevokeEndpointAsync(profileId, host, port); }
        catch { /* 端点凭据可能已被清理或用户已删除，忽略 */ }
        try { await RemovePendingRevocationAsync(profileId, host, port); }
        catch { /* 尽力清理待撤销记录 */ }
    }

    private static async Task AddPendingRevocationAsync(Guid profileId, string host, int port)
    {
        await _fileLock.WaitAsync();
        try
        {
            var entries = await ReadPendingEntriesAsync();
            entries.Add(new PendingRevocationEntry(profileId, host, port));
            await WritePendingEntriesAsync(entries);
        }
        finally { _fileLock.Release(); }
    }

    private static async Task RemovePendingRevocationAsync(Guid profileId, string host, int port)
    {
        await _fileLock.WaitAsync();
        try
        {
            var entries = await ReadPendingEntriesAsync();
            entries.RemoveAll(e => e.ProfileId == profileId && e.Host == host && e.Port == port);
            await WritePendingEntriesAsync(entries);
        }
        finally { _fileLock.Release(); }
    }

    private static async Task<List<PendingRevocationEntry>> ReadPendingEntriesAsync()
    {
        if (!File.Exists(PendingRevocationsPath)) return [];
        try
        {
            await using var stream = File.OpenRead(PendingRevocationsPath);
            return await JsonSerializer.DeserializeAsync<List<PendingRevocationEntry>>(stream) ?? [];
        }
        catch { return []; }
    }

    private static async Task WritePendingEntriesAsync(List<PendingRevocationEntry> entries)
    {
        Directory.CreateDirectory(TempDirectory);
        var tmp = PendingRevocationsPath + ".tmp";
        await using (var stream = File.Create(tmp))
            await JsonSerializer.SerializeAsync(stream, entries);
        File.Move(tmp, PendingRevocationsPath, overwrite: true);
    }
}
