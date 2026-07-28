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

    public string? LastRecoveryNotice { get; private set; }

    public JsonProfileStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RemoteDesktopManager", "profiles.v1.json");
    }

    public async Task<AppData> LoadAsync(CancellationToken cancellationToken = default)
    {
        LastRecoveryNotice = null;
        if (!File.Exists(_filePath)) return new AppData();
        try
        {
            await using var stream = File.OpenRead(_filePath);
            var data = await JsonSerializer.DeserializeAsync<AppData>(stream, SerializerOptions, cancellationToken)
                ?? throw new InvalidDataException("配置文件内容为空。");
            return Migrate(data);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            // 配置损坏或版本不受支持：把原文件挪到带时间戳的备份，返回空配置让应用仍能启动，
            // 避免用户被挡在门外，同时不静默丢弃原始数据。取消请求不算损坏，照常向上抛出。
            LastRecoveryNotice = QuarantineCorruptFile(ex);
            return new AppData();
        }
    }

    private static AppData Migrate(AppData data)
    {
        if (data.SchemaVersion > AppData.CurrentSchemaVersion)
            throw new InvalidDataException($"不支持的配置版本：{data.SchemaVersion}。");

        data.Profiles ??= [];
        data.Groups ??= [];
        data.Theme = data.Theme is "System" or "Light" or "Dark" ? data.Theme : "System";
        if (data.AutoRefreshSeconds < 0) data.AutoRefreshSeconds = 0;
        data.SchemaVersion = AppData.CurrentSchemaVersion;

        foreach (var profile in data.Profiles)
        {
            profile.Tags ??= [];
            profile.Options ??= new RdpOptions();
            profile.ExtraProperties ??= [];
            profile.Notes ??= string.Empty;
            profile.Username ??= string.Empty;
            profile.Name ??= string.Empty;
            profile.Host ??= string.Empty;
        }

        foreach (var group in data.Groups)
        {
            group.Name ??= string.Empty;
        }

        return data;
    }

    private string QuarantineCorruptFile(Exception cause)
    {
        try
        {
            var stamp = File.GetLastWriteTime(_filePath).ToString("yyyyMMdd-HHmmss");
            var backup = _filePath + $".corrupt-{stamp}.json";
            for (var i = 2; File.Exists(backup); i++) backup = _filePath + $".corrupt-{stamp}-{i}.json";
            File.Move(_filePath, backup, false);
            return $"配置文件无法读取（{cause.Message}），已备份为 {Path.GetFileName(backup)} 并以空配置启动。";
        }
        catch
        {
            return $"配置文件无法读取（{cause.Message}），已以空配置启动；请检查 {Path.GetFileName(_filePath)}。";
        }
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
