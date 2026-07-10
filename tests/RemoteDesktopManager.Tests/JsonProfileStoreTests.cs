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
    public async Task Load_RejectsUnknownSchema()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "{\"schemaVersion\":99}");
            await Assert.ThrowsAsync<InvalidDataException>(() => new JsonProfileStore(path).LoadAsync());
        }
        finally { File.Delete(path); }
    }
}
