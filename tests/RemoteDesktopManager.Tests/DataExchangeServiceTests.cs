using System.IO;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Infrastructure.Exchange;

namespace RemoteDesktopManager.Tests;

public sealed class DataExchangeServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DataExchangeService _service;

    public DataExchangeServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RdpMgrExchangeTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _service = new DataExchangeService(new RdpFileCodec());
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort */ }
    }

    // ── JSON 导入导出 ────────────────────────────────────────────────────────

    [Fact]
    public async Task ExportImportJson_RoundTrip_PreservesProfiles()
    {
        var data = new AppData
        {
            Profiles = [new RemoteProfile { Name = "服务器A", Host = "192.168.1.1", Port = 3389 }],
            Groups = [new RemoteGroup { Name = "生产" }]
        };
        var path = Path.Combine(_tempDir, "backup.json");

        await _service.ExportJsonAsync(path, data);
        var loaded = await _service.ImportJsonAsync(path);

        Assert.Single(loaded.Profiles);
        Assert.Equal("服务器A", loaded.Profiles[0].Name);
        Assert.Equal("192.168.1.1", loaded.Profiles[0].Host);
    }

    [Fact]
    public async Task ImportJson_WrongVersion_Throws()
    {
        // Write a JSON with a future schema version
        var path = Path.Combine(_tempDir, "future.json");
        await File.WriteAllTextAsync(path, """{"schemaVersion":99,"profiles":[],"groups":[]}""");

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportJsonAsync(path));
    }

    [Fact]
    public async Task ImportJson_EmptyFile_Throws()
    {
        var path = Path.Combine(_tempDir, "empty.json");
        await File.WriteAllTextAsync(path, "null");

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportJsonAsync(path));
    }

    [Fact]
    public async Task ImportJson_FileTooBig_Throws()
    {
        var path = Path.Combine(_tempDir, "big.json");
        // Write a file bigger than 10 MB
        await File.WriteAllBytesAsync(path, new byte[11 * 1024 * 1024]);

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportJsonAsync(path));
    }

    [Fact]
    public async Task ImportJson_ProfileWithBlankHost_IsRejected()
    {
        // A profile with a blank host should cause ImportJsonAsync to throw
        var data = new AppData
        {
            SchemaVersion = AppData.CurrentSchemaVersion,
            Profiles = [new RemoteProfile { Name = "Bad", Host = "" }],
            Groups = []
        };
        var path = Path.Combine(_tempDir, "bad_host.json");
        // Export so we get valid schema version JSON, then re-import
        await _service.ExportJsonAsync(path, data);

        // Since export clones profiles, the blank host survives serialization
        // Import should detect invalid host and throw
        await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportJsonAsync(path));
    }

    // ── RDP 导入导出 ─────────────────────────────────────────────────────────

    [Fact]
    public async Task ImportRdp_ValidFile_ParsesProfile()
    {
        var rdpContent = "full address:s:server.example.com\nusername:s:admin\n";
        var path = Path.Combine(_tempDir, "test.rdp");
        await File.WriteAllTextAsync(path, rdpContent);

        var profiles = await _service.ImportRdpAsync([path]);

        Assert.Single(profiles);
        Assert.Equal("server.example.com", profiles[0].Host);
        Assert.Equal("admin", profiles[0].Username);
    }

    [Fact]
    public async Task ImportRdp_FileTooBig_Throws()
    {
        var path = Path.Combine(_tempDir, "big.rdp");
        await File.WriteAllBytesAsync(path, new byte[65 * 1024]); // > 64 KB

        await Assert.ThrowsAsync<InvalidDataException>(() => _service.ImportRdpAsync([path]));
    }

    [Fact]
    public async Task ExportRdp_MultipleProfiles_CreatesDistinctFiles()
    {
        var profiles = new[]
        {
            new RemoteProfile { Name = "Server A", Host = "a.example.com" },
            new RemoteProfile { Name = "Server B", Host = "b.example.com" }
        };
        var outDir = Path.Combine(_tempDir, "rdp_out");

        await _service.ExportRdpAsync(outDir, profiles);

        var files = Directory.GetFiles(outDir, "*.rdp");
        Assert.Equal(2, files.Length);
    }

    [Fact]
    public async Task ExportRdp_DuplicateNames_DeduplicatesFileNames()
    {
        var profiles = new[]
        {
            new RemoteProfile { Name = "Server", Host = "a.example.com" },
            new RemoteProfile { Name = "Server", Host = "b.example.com" }
        };
        var outDir = Path.Combine(_tempDir, "rdp_dedup");

        await _service.ExportRdpAsync(outDir, profiles);

        var files = Directory.GetFiles(outDir, "*.rdp")
                             .Select(Path.GetFileName)
                             .OrderBy(f => f)
                             .ToArray();
        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => f == "Server.rdp");
        Assert.Contains(files, f => f == "Server (2).rdp");
    }

    [Fact]
    public async Task ExportRdp_IllegalNameChars_FallsBackToSanitizedName()
    {
        var profiles = new[]
        {
            new RemoteProfile { Name = "Server<>:", Host = "x.example.com" }
        };
        var outDir = Path.Combine(_tempDir, "rdp_illegal");

        await _service.ExportRdpAsync(outDir, profiles);

        var files = Directory.GetFiles(outDir, "*.rdp");
        Assert.Single(files); // must produce exactly one file
        Assert.DoesNotContain("<", Path.GetFileName(files[0]));
    }

    [Fact]
    public async Task ExportRdp_AllIllegalChars_FallsBackToDefaultName()
    {
        var profiles = new[]
        {
            new RemoteProfile { Name = "<>:\"/\\|?*", Host = "x.example.com" }
        };
        var outDir = Path.Combine(_tempDir, "rdp_allillegal");

        await _service.ExportRdpAsync(outDir, profiles);

        var files = Directory.GetFiles(outDir, "*.rdp");
        Assert.Single(files);
        Assert.Contains("远程桌面", Path.GetFileName(files[0]));
    }

    [Fact]
    public async Task ExportImportRdp_RoundTrip_PreservesHost()
    {
        var profile = new RemoteProfile { Name = "MyServer", Host = "10.0.0.1", Port = 3389 };
        var outDir = Path.Combine(_tempDir, "rdp_roundtrip");

        await _service.ExportRdpAsync(outDir, [profile]);

        var exported = Directory.GetFiles(outDir, "*.rdp");
        Assert.Single(exported);

        var reimported = await _service.ImportRdpAsync(exported);
        Assert.Single(reimported);
        Assert.Equal("10.0.0.1", reimported[0].Host);
    }
}
