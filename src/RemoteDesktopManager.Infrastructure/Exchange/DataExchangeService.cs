using System.Text.Json;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Infrastructure.Storage;

namespace RemoteDesktopManager.Infrastructure.Exchange;

public sealed class DataExchangeService(IRdpFileCodec codec) : IDataExchangeService
{
    // D4: 文件大小上限，防止超大文件直接读入内存
    private const long MaxJsonImportBytes = 10 * 1024 * 1024;  // 10 MB
    private const long MaxRdpImportBytes  = 64 * 1024;          // 64 KB

    public async Task ExportJsonAsync(string path, AppData data, CancellationToken cancellationToken = default)
    {
        var export = new AppData
        {
            Groups   = data.Groups.Select(g => new RemoteGroup { Id = g.Id, Name = g.Name }).ToList(),
            Profiles = data.Profiles.Select(p => p.Clone()).ToList(),
            Theme    = data.Theme
        };
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, export, JsonProfileStore.SerializerOptions, cancellationToken);
    }

    public async Task<AppData> ImportJsonAsync(string path, CancellationToken cancellationToken = default)
    {
        // D4: 拒绝超大备份文件
        var fileInfo = new FileInfo(path);
        if (fileInfo.Length > MaxJsonImportBytes)
            throw new InvalidDataException($"备份文件过大（{fileInfo.Length / 1024} KB），超过 {MaxJsonImportBytes / 1024 / 1024} MB 限制。");

        await using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<AppData>(stream, JsonProfileStore.SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException("备份文件内容为空。");
        if (data.SchemaVersion != AppData.CurrentSchemaVersion)
            throw new InvalidDataException($"不支持的备份版本：{data.SchemaVersion}。");

        // F2: 防御性数据结构校验
        data.Profiles ??= [];
        data.Groups   ??= [];
        // 移除 Host 为空的无效 Profile，记录数量
        var before = data.Profiles.Count;
        data.Profiles.RemoveAll(p => string.IsNullOrWhiteSpace(p.Host));
        var removed = before - data.Profiles.Count;
        if (removed > 0)
            throw new InvalidDataException($"备份文件包含 {removed} 条无效连接（主机名为空），已跳过。如需继续，请检查备份文件。");

        return data;
    }

    public async Task<List<RemoteProfile>> ImportRdpAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        var result = new List<RemoteProfile>();
        foreach (var path in paths)
        {
            // D4: 拒绝超大 RDP 文件
            var fileInfo = new FileInfo(path);
            if (fileInfo.Length > MaxRdpImportBytes)
                throw new InvalidDataException($"RDP 文件 \"{Path.GetFileName(path)}\" 过大（{fileInfo.Length} 字节），超过 {MaxRdpImportBytes / 1024} KB 限制。");

            var text = await File.ReadAllTextAsync(path, cancellationToken);
            result.Add(codec.Parse(text, Path.GetFileNameWithoutExtension(path)));
        }
        return result;
    }

    /// <summary>
    /// F6: 返回导出摘要，包括哪些文件因名称含非法字符而被重命名。
    /// </summary>
    public async Task<List<(RemoteProfile Profile, string FileName, bool WasRenamed)>> ExportRdpWithSummaryAsync(
        string directory, IEnumerable<RemoteProfile> profiles, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // F5: 预先登记目标目录已有的 .rdp 文件名，防止本次导出覆盖用户已有文件。
        foreach (var existing in Directory.EnumerateFiles(directory, "*.rdp"))
            usedNames.Add(Path.GetFileNameWithoutExtension(existing));
        var summary   = new List<(RemoteProfile Profile, string FileName, bool WasRenamed)>();
        foreach (var profile in profiles)
        {
            var baseName = string.Join("_", profile.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
            var wasRenamed = string.IsNullOrWhiteSpace(baseName) || baseName != profile.Name.Trim();
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "远程桌面";
            var name = baseName;
            for (var i = 2; !usedNames.Add(name); i++) name = $"{baseName} ({i})";
            await File.WriteAllTextAsync(Path.Combine(directory, name + ".rdp"), codec.Serialize(profile), new System.Text.UnicodeEncoding(false, true), cancellationToken);
            summary.Add((profile, name + ".rdp", wasRenamed));
        }
        return summary;
    }

    // IDataExchangeService 接口实现（向后兼容，内部委托给带摘要的版本）
    public async Task ExportRdpAsync(string directory, IEnumerable<RemoteProfile> profiles, CancellationToken cancellationToken = default)
        => await ExportRdpWithSummaryAsync(directory, profiles, cancellationToken);
}
