using System.IO;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Infrastructure.Storage;

namespace RemoteDesktopManager.Tests;

public sealed class JsonProfileStoreTests
{
    [Fact]
    public async Task SaveAndLoad_PreservesProfilesAndLeavesNoTempFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            var store = new JsonProfileStore(path);
            var data = new AppData { Profiles = [new RemoteProfile { Name = "测试", Host = "server", Tags = ["生产"] }] };
            await store.SaveAsync(data);
            var loaded = await store.LoadAsync();

            Assert.Single(loaded.Profiles);
            Assert.Equal("测试", loaded.Profiles[0].Name);
            Assert.False(File.Exists(path + ".tmp"));
            Assert.DoesNotContain("password", await File.ReadAllTextAsync(path), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Load_QuarantinesCorruptFileAndStartsEmpty()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{ this is not valid json");
            var store = new JsonProfileStore(path);

            var loaded = await store.LoadAsync();

            Assert.Empty(loaded.Profiles);
            Assert.NotNull(store.LastRecoveryNotice);
            Assert.False(File.Exists(path)); // 原文件已被挪走
            Assert.NotEmpty(Directory.GetFiles(directory, "*.corrupt-*.json"));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Load_QuarantinesUnknownSchema()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{\"schemaVersion\":99}");
            var store = new JsonProfileStore(path);

            var loaded = await store.LoadAsync();

            Assert.Empty(loaded.Profiles);
            Assert.NotNull(store.LastRecoveryNotice);
            Assert.NotEmpty(Directory.GetFiles(directory, "*.corrupt-*.json"));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Load_MigratesOlderSchemaAndNormalizesDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, """
                {
                  "schemaVersion": 0,
                  "theme": "Unexpected",
                  "autoRefreshSeconds": -5,
                  "groups": [{ "name": "生产" }],
                  "profiles": [{ "name": "A", "host": "server" }]
                }
                """);
            var store = new JsonProfileStore(path);

            var loaded = await store.LoadAsync();

            Assert.Equal(AppData.CurrentSchemaVersion, loaded.SchemaVersion);
            Assert.Equal("System", loaded.Theme);
            Assert.Equal(0, loaded.AutoRefreshSeconds);
            Assert.Single(loaded.Groups);
            Assert.Single(loaded.Profiles);
            Assert.Null(store.LastRecoveryNotice);
            Assert.True(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Load_SchemaVersionOneWithoutIgnoredUpdateVersion_LoadsNullWithoutRecovery()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(path, "{\"schemaVersion\":1}");
            var store = new JsonProfileStore(path);

            var loaded = await store.LoadAsync();

            Assert.Equal(AppData.CurrentSchemaVersion, loaded.SchemaVersion);
            Assert.Null(loaded.IgnoredUpdateVersion);
            Assert.Null(store.LastRecoveryNotice);
            Assert.True(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task SaveAndLoad_PreservesIgnoredUpdateVersionAndCurrentSchemaVersion()
    {
        var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "profiles.json");
        try
        {
            var store = new JsonProfileStore(path);
            var data = new AppData { IgnoredUpdateVersion = "1.2.0" };

            await store.SaveAsync(data);
            var loaded = await store.LoadAsync();

            Assert.Equal("1.2.0", loaded.IgnoredUpdateVersion);
            Assert.Equal(AppData.CurrentSchemaVersion, loaded.SchemaVersion);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
