using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Infrastructure.Storage;

public sealed class JsonProfileStore : IProfileStore
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly string _filePath;

    public JsonProfileStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RemoteDesktopManager", "profiles.v1.json");
    }

    public async Task<AppData> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_filePath)) return new AppData();
        await using var stream = File.OpenRead(_filePath);
        var data = await JsonSerializer.DeserializeAsync<AppData>(stream, SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException("配置文件内容为空。");
        if (data.SchemaVersion != AppData.CurrentSchemaVersion)
            throw new InvalidDataException($"不支持的配置版本：{data.SchemaVersion}。");
        data.Profiles ??= [];
        data.Groups ??= [];
        return data;
    }

    public async Task SaveAsync(AppData data, CancellationToken cancellationToken = default)
    {
        data.SchemaVersion = AppData.CurrentSchemaVersion;
        var directory = Path.GetDirectoryName(_filePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = _filePath + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, data, SerializerOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(tempPath, _filePath, true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
