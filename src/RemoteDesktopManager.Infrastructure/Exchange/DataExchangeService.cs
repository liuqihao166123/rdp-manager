using System.Text.Json;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Infrastructure.Storage;

namespace RemoteDesktopManager.Infrastructure.Exchange;

public sealed class DataExchangeService(IRdpFileCodec codec)
{
    public async Task ExportJsonAsync(string path, AppData data, CancellationToken cancellationToken = default)
    {
        var export = new AppData
        {
            Groups = data.Groups.Select(g => new RemoteGroup { Id = g.Id, Name = g.Name }).ToList(),
            Profiles = data.Profiles.Select(p => p.Clone()).ToList(),
            Theme = data.Theme
        };
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, export, JsonProfileStore.SerializerOptions, cancellationToken);
    }

    public async Task<AppData> ImportJsonAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var data = await JsonSerializer.DeserializeAsync<AppData>(stream, JsonProfileStore.SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException("备份文件内容为空。");
        if (data.SchemaVersion != AppData.CurrentSchemaVersion)
            throw new InvalidDataException($"不支持的备份版本：{data.SchemaVersion}。");
        return data;
    }

    public async Task<List<RemoteProfile>> ImportRdpAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        var result = new List<RemoteProfile>();
        foreach (var path in paths)
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken);
            result.Add(codec.Parse(text, Path.GetFileNameWithoutExtension(path)));
        }
        return result;
    }

    public async Task ExportRdpAsync(string directory, IEnumerable<RemoteProfile> profiles, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in profiles)
        {
            var baseName = string.Join("_", profile.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "远程桌面";
            var name = baseName;
            for (var i = 2; !usedNames.Add(name); i++) name = $"{baseName} ({i})";
            await File.WriteAllTextAsync(Path.Combine(directory, name + ".rdp"), codec.Serialize(profile), new System.Text.UnicodeEncoding(false, true), cancellationToken);
        }
    }
}
