# 检测更新功能实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 为 WPF RDP 管理器增加基于 GitHub Releases 的稳定版检测、侧栏入口、更新详情、忽略版本、可信发布页跳转和自动 Release 发布。

**Architecture:** Core 定义更新结果与 `IUpdateService`；Infrastructure 使用注入的 `HttpClient` 请求固定仓库的 GitHub `/releases/latest`；App 的 `MainViewModel` 管理检查状态、取消和忽略版本，专用 `UpdateWindow` 展示纯文本详情。应用只打开通过二次校验的 GitHub 发布页，不下载或执行安装包。

**Tech Stack:** .NET 8、WPF、CommunityToolkit.Mvvm、System.Net.Http、System.Text.Json、xUnit、GitHub Actions、Inno Setup 6。

---

## 文件职责

### 新建

- `src/RemoteDesktopManager.Core/Models/UpdateModels.cs`：更新状态、结果、Release 信息与版本显示规则。
- `src/RemoteDesktopManager.Infrastructure/Updates/GitHubUpdateService.cs`：固定 GitHub API 客户端、版本比较、大小限制和错误映射。
- `src/RemoteDesktopManager.App/UpdateWindow.xaml`：更新详情对话框。
- `src/RemoteDesktopManager.App/UpdateWindow.xaml.cs`：对话框结果，不处理网络。
- `src/RemoteDesktopManager.App/UpdateReleasePageLauncher.cs`：执行前二次校验可信 URI，并通过默认浏览器打开。
- `tests/RemoteDesktopManager.Tests/GitHubUpdateServiceTests.cs`：HTTP、JSON、版本、URL、大小限制和取消测试。
- `tests/RemoteDesktopManager.Tests/FakeUpdateService.cs`：ViewModel 测试替身。
- `tests/RemoteDesktopManager.Tests/UpdateReleasePageLauncherTests.cs`：浏览器执行边界测试，不真正启动浏览器。
- `scripts/verify-release-version.ps1`：校验 tag、csproj、Inno Setup 三处版本一致。
- `.github/workflows/release.yml`：tag 驱动的构建、测试、打包和 GitHub Release。

### 修改

- `src/RemoteDesktopManager.Core/Models/AppData.cs`：新增向后兼容的 `IgnoredUpdateVersion`。
- `src/RemoteDesktopManager.Core/Services/Contracts.cs`：新增 `IUpdateService`。
- `src/RemoteDesktopManager.App/App.xaml.cs`：注册 `HttpClient` 与更新服务。
- `src/RemoteDesktopManager.App/ViewModels/MainViewModel.cs`：更新状态、自动/手动检查、忽略、计时复位和取消。
- `src/RemoteDesktopManager.App/MainWindow.xaml`：侧栏常驻入口。
- `src/RemoteDesktopManager.App/MainWindow.xaml.cs`：启动静默检查、手动检查和详情操作。
- `src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj`：版本改为 `1.2.0`。
- `installer/RemoteDesktopManager.iss`：版本改为 `1.2.0`。
- `tests/RemoteDesktopManager.Tests/JsonProfileStoreTests.cs`：旧配置兼容和忽略版本往返。
- `tests/RemoteDesktopManager.Tests/MainViewModelTests.cs`：更新流程、重复检查、取消和持久化测试。
- `README.md`、`CLAUDE.md`：用户功能、安全边界和发布规则。

---

### Task 0：恢复依赖并确认基线

**Files:** 无源码改动。

- [ ] **Step 1：恢复、构建并运行现有测试**

Run:

```powershell
.\scripts\build.ps1 -Configuration Debug
```

Expected: restore、build、test 成功；当前基线测试全部通过，0 warnings，0 errors。该步骤会在之前清理 `bin/obj` 后重新生成资产文件。

- [ ] **Step 2：确认功能分支和干净基线**

Run:

```bash
git branch --show-current
git status --short
```

Expected: 分支为 `feature/update-check`；除本计划文档外没有意外改动。

---

### Task 1：定义更新领域模型、契约和配置字段

**Files:**
- Create: `src/RemoteDesktopManager.Core/Models/UpdateModels.cs`
- Modify: `src/RemoteDesktopManager.Core/Models/AppData.cs:3-13`
- Modify: `src/RemoteDesktopManager.Core/Services/Contracts.cs:19-49`
- Modify: `tests/RemoteDesktopManager.Tests/JsonProfileStoreTests.cs`

- [ ] **Step 1：先写旧配置兼容与新字段往返测试**

在 `JsonProfileStoreTests.cs` 增加：

```csharp
[Fact]
public async Task Load_OldJsonWithoutIgnoredUpdateVersion_DefaultsToNull()
{
    var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "profiles.json");
    try
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(path,
            "{\"schemaVersion\":1,\"profiles\":[],\"groups\":[],\"theme\":\"System\",\"autoRefreshSeconds\":90}");
        var store = new JsonProfileStore(path);

        var loaded = await store.LoadAsync();

        Assert.Null(loaded.IgnoredUpdateVersion);
        Assert.Null(store.LastRecoveryNotice);
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}

[Fact]
public async Task SaveAndLoad_RoundTripsIgnoredUpdateVersion()
{
    var directory = Path.Combine(Path.GetTempPath(), "RdpManagerTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "profiles.json");
    try
    {
        var store = new JsonProfileStore(path);
        await store.SaveAsync(new AppData { IgnoredUpdateVersion = "1.2.0" });

        var loaded = await store.LoadAsync();

        Assert.Equal("1.2.0", loaded.IgnoredUpdateVersion);
        Assert.Equal(AppData.CurrentSchemaVersion, loaded.SchemaVersion);
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
```

- [ ] **Step 2：运行测试确认红灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~JsonProfileStoreTests"
```

Expected: 编译失败，提示 `AppData` 不包含 `IgnoredUpdateVersion`。

- [ ] **Step 3：添加完整领域模型与契约**

创建 `UpdateModels.cs`：

```csharp
namespace RemoteDesktopManager.Core.Models;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed
}

public sealed record UpdateInfo(
    Version Version,
    string Title,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    Uri ReleasePage)
{
    public string VersionText => Version.Revision > 0 ? Version.ToString(4) : Version.ToString(3);
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    UpdateInfo? Update = null,
    string? ErrorMessage = null)
{
    public static UpdateCheckResult Current() => new(UpdateCheckStatus.UpToDate);
    public static UpdateCheckResult Available(UpdateInfo update) => new(UpdateCheckStatus.UpdateAvailable, update);
    public static UpdateCheckResult Failure(string message) => new(UpdateCheckStatus.Failed, ErrorMessage: message);
}
```

在 `AppData.cs` 添加：

```csharp
/// <summary>用户选择不再自动提醒的稳定版本；手动检测不受此值影响。</summary>
public string? IgnoredUpdateVersion { get; set; }
```

在 `Contracts.cs` 添加：

```csharp
public interface IUpdateService
{
    Task<UpdateCheckResult> CheckLatestAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default);
}
```

- [ ] **Step 4：运行存储测试确认绿灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~JsonProfileStoreTests"
```

Expected: `JsonProfileStoreTests` 全部通过，`CurrentSchemaVersion` 仍为 1。

- [ ] **Step 5：提交领域边界**

```bash
git add src/RemoteDesktopManager.Core/Models/UpdateModels.cs src/RemoteDesktopManager.Core/Models/AppData.cs src/RemoteDesktopManager.Core/Services/Contracts.cs tests/RemoteDesktopManager.Tests/JsonProfileStoreTests.cs
git commit -m "feat: 定义应用更新领域模型与配置"
```

---

### Task 2：以 TDD 实现 GitHub Releases 更新服务

**Files:**
- Create: `src/RemoteDesktopManager.Infrastructure/Updates/GitHubUpdateService.cs`
- Create: `tests/RemoteDesktopManager.Tests/GitHubUpdateServiceTests.cs`

- [ ] **Step 1：创建测试文件并写成功、比较和请求头测试**

测试文件使用以下 Handler 和工厂，所有测试只使用内存响应：

```csharp
using System.Net;
using System.Text;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Infrastructure.Updates;

namespace RemoteDesktopManager.Tests;

public sealed class GitHubUpdateServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> response)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return response(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private static string ReleaseJson(
        string tag = "v1.2.0",
        string url = "https://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0",
        bool draft = false,
        bool prerelease = false,
        string body = "可靠性改进") => $$"""
        {
          "tag_name":"{{tag}}",
          "html_url":"{{url}}",
          "name":"RDP 管理器 {{tag}}",
          "body":{{System.Text.Json.JsonSerializer.Serialize(body)}},
          "published_at":"2026-07-28T01:00:00Z",
          "draft":{{draft.ToString().ToLowerInvariant()}},
          "prerelease":{{prerelease.ToString().ToLowerInvariant()}}
        }
        """;

    private static (GitHubUpdateService Service, StubHandler Handler) CreateService(string json)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(json)));
        return (new GitHubUpdateService(new HttpClient(handler)), handler);
    }

    [Fact]
    public async Task CheckLatestAsync_NewerStableRelease_ReturnsUpdateAndRequiredHeaders()
    {
        var (service, handler) = CreateService(ReleaseJson());

        var result = await service.CheckLatestAsync(new Version(1, 1, 9));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(new Version(1, 2, 0, 0), result.Update!.Version);
        Assert.Equal("1.2.0", result.Update.VersionText);
        Assert.Equal("可靠性改进", result.Update.ReleaseNotes);
        Assert.Contains(handler.LastRequest!.Headers.UserAgent, p => p.Product?.Name == "RemoteDesktopManager");
        Assert.Contains(handler.LastRequest.Headers.Accept, p => p.MediaType == "application/vnd.github+json");
    }

    [Theory]
    [InlineData("1.2.0", "1.1.9", UpdateCheckStatus.UpdateAvailable)]
    [InlineData("v1.10.0", "1.9.0", UpdateCheckStatus.UpdateAvailable)]
    [InlineData("v1.2.0", "1.2.0", UpdateCheckStatus.UpToDate)]
    [InlineData("v1.1.9", "1.2.0", UpdateCheckStatus.UpToDate)]
    [InlineData("v1.2.0.1", "1.2.0", UpdateCheckStatus.UpdateAvailable)]
    public async Task CheckLatestAsync_ComparesNumericVersions(string tag, string current, UpdateCheckStatus expected)
    {
        var (service, _) = CreateService(ReleaseJson(tag));
        var result = await service.CheckLatestAsync(Version.Parse(current));
        Assert.Equal(expected, result.Status);
    }
}
```

- [ ] **Step 2：运行测试确认红灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~GitHubUpdateServiceTests"
```

Expected: 编译失败，提示 `GitHubUpdateService` 不存在。

- [ ] **Step 3：继续添加安全、错误和取消测试**

在同一测试类中添加：

```csharp
[Theory]
[InlineData("http://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0")]
[InlineData("https://evil.example/releases/tag/v1.2.0")]
[InlineData("https://github.com/other/repository/releases/tag/v1.2.0")]
public async Task CheckLatestAsync_UntrustedReleaseUrl_ReturnsFailed(string url)
{
    var (service, _) = CreateService(ReleaseJson(url: url));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("地址", result.ErrorMessage);
}

[Theory]
[InlineData(true, false)]
[InlineData(false, true)]
public async Task CheckLatestAsync_DraftOrPrerelease_ReturnsFailed(bool draft, bool prerelease)
{
    var (service, _) = CreateService(ReleaseJson(draft: draft, prerelease: prerelease));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("稳定版本", result.ErrorMessage);
}

[Theory]
[InlineData("v1.2")]
[InlineData("v1.2.0-beta.1")]
[InlineData("release-1.2.0")]
public async Task CheckLatestAsync_InvalidTag_ReturnsFailed(string tag)
{
    var (service, _) = CreateService(ReleaseJson(tag));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("版本号", result.ErrorMessage);
}

[Theory]
[InlineData(HttpStatusCode.NotFound, "尚未发布")]
[InlineData(HttpStatusCode.Forbidden, "请求受限")]
[InlineData(HttpStatusCode.TooManyRequests, "请求受限")]
public async Task CheckLatestAsync_HttpFailure_ReturnsFriendlyFailure(HttpStatusCode status, string fragment)
{
    var handler = new StubHandler((_, _) => Task.FromResult(Json("{}", status)));
    var service = new GitHubUpdateService(new HttpClient(handler));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains(fragment, result.ErrorMessage);
}

[Fact]
public async Task CheckLatestAsync_InvalidJson_ReturnsFailed()
{
    var (service, _) = CreateService("{ invalid json");
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("解析", result.ErrorMessage);
}

[Fact]
public async Task CheckLatestAsync_OverlongNotes_AreTruncated()
{
    var (service, _) = CreateService(ReleaseJson(body: new string('x', 25_000)));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(20_000, result.Update!.ReleaseNotes.Length);
    Assert.EndsWith("…", result.Update.ReleaseNotes);
}

[Fact]
public async Task CheckLatestAsync_OversizedResponse_ReturnsFailed()
{
    var huge = new string('x', 300_000);
    var handler = new StubHandler((_, _) => Task.FromResult(Json(huge)));
    var service = new GitHubUpdateService(new HttpClient(handler));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("过大", result.ErrorMessage);
}

[Fact]
public async Task CheckLatestAsync_CallerCancellation_ThrowsOperationCanceledException()
{
    var handler = new StubHandler(async (_, token) =>
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
        return Json("{}");
    });
    var service = new GitHubUpdateService(new HttpClient(handler));
    using var cts = new CancellationTokenSource();
    cts.Cancel();
    await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => service.CheckLatestAsync(new Version(1, 1, 9), cts.Token));
}

[Fact]
public async Task CheckLatestAsync_HttpCancellationWithoutCallerCancellation_ReturnsTimeoutFailure()
{
    var handler = new StubHandler((_, _) => throw new TaskCanceledException());
    var service = new GitHubUpdateService(new HttpClient(handler));
    var result = await service.CheckLatestAsync(new Version(1, 1, 9));
    Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    Assert.Contains("超时", result.ErrorMessage);
}
```

- [ ] **Step 4：实现完整 GitHubUpdateService**

创建 `GitHubUpdateService.cs`，实现下列固定结构和规则：

```csharp
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Infrastructure.Updates;

public sealed class GitHubUpdateService(HttpClient httpClient) : IUpdateService
{
    private const int MaxResponseBytes = 256 * 1024;
    private const int MaxReleaseNotesChars = 20_000;
    private const string TrustedReleasePrefix = "/liuqihao166123/rdp-manager/releases/";
    private static readonly Uri LatestReleaseApi = new(
        "https://api.github.com/repos/liuqihao166123/rdp-manager/releases/latest");
    private readonly HttpClient _httpClient = httpClient;

    public async Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.ParseAdd("RemoteDesktopManager/1.0");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        try
        {
            using var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) return MapHttpFailure(response.StatusCode);
            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
                return UpdateCheckResult.Failure("更新服务响应过大。");

            var payload = await ReadLimitedAsync(response.Content, cancellationToken);
            if (payload is null) return UpdateCheckResult.Failure("更新服务响应过大。");
            var release = JsonSerializer.Deserialize<ReleaseDto>(payload);
            if (release is null) return UpdateCheckResult.Failure("无法解析更新服务响应。");
            if (release.Draft || release.Prerelease)
                return UpdateCheckResult.Failure("更新源返回的不是正式稳定版本。");
            if (!TryParseStableVersion(release.TagName, out var remoteVersion))
                return UpdateCheckResult.Failure("更新源返回了无效的版本号。");
            if (!Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var releasePage) || !IsTrustedReleasePage(releasePage))
                return UpdateCheckResult.Failure("更新地址未通过安全校验。");

            var normalizedCurrent = Normalize(currentVersion);
            if (remoteVersion.CompareTo(normalizedCurrent) <= 0) return UpdateCheckResult.Current();

            var notes = release.Body ?? string.Empty;
            if (notes.Length > MaxReleaseNotesChars)
                notes = string.Concat(notes.AsSpan(0, MaxReleaseNotesChars - 1), "…");
            var title = string.IsNullOrWhiteSpace(release.Name) ? $"RDP 管理器 {VersionText(remoteVersion)}" : release.Name.Trim();
            return UpdateCheckResult.Available(new UpdateInfo(
                remoteVersion, title, notes, release.PublishedAt, releasePage));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return UpdateCheckResult.Failure("检测更新超时，请稍后重试。");
        }
        catch (HttpRequestException)
        {
            return UpdateCheckResult.Failure("无法连接到 GitHub，请检查网络后重试。");
        }
        catch (JsonException)
        {
            return UpdateCheckResult.Failure("无法解析更新服务响应。");
        }
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0) return memory.ToArray();
            if (memory.Length + read > MaxResponseBytes) return null;
            memory.Write(buffer, 0, read);
        }
    }

    private static UpdateCheckResult MapHttpFailure(HttpStatusCode status) => status switch
    {
        HttpStatusCode.NotFound => UpdateCheckResult.Failure("GitHub 尚未发布可用稳定版本。"),
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => UpdateCheckResult.Failure("GitHub 更新请求受限，请稍后重试。"),
        _ => UpdateCheckResult.Failure($"GitHub 更新服务暂时不可用（HTTP {(int)status}）。")
    };

    private static bool TryParseStableVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var value = tag.Trim();
        if (value.StartsWith('v')) value = value[1..];
        var parts = value.Split('.');
        if (parts.Length is not (3 or 4) || parts.Any(p => p.Length == 0 || !p.All(char.IsDigit))) return false;
        if (!Version.TryParse(value, out var parsed)) return false;
        version = Normalize(parsed);
        return true;
    }

    private static Version Normalize(Version version) => new(
        version.Major,
        version.Minor,
        Math.Max(0, version.Build),
        Math.Max(0, version.Revision));

    private static string VersionText(Version version) =>
        version.Revision > 0 ? version.ToString(4) : version.ToString(3);

    private static bool IsTrustedReleasePage(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith(TrustedReleasePrefix, StringComparison.OrdinalIgnoreCase);

    private sealed record ReleaseDto(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease);
}
```

将 `HttpClient.Timeout` 在 DI 注册时设为 8 秒；该服务把非调用方取消的 `TaskCanceledException` 映射为超时失败。

- [ ] **Step 5：运行服务测试确认绿灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~GitHubUpdateServiceTests"
```

Expected: 全部通过，不访问真实网络。

- [ ] **Step 6：提交服务实现**

```bash
git add src/RemoteDesktopManager.Infrastructure/Updates/GitHubUpdateService.cs tests/RemoteDesktopManager.Tests/GitHubUpdateServiceTests.cs
git commit -m "feat: 实现 GitHub Releases 更新检查服务"
```

---

### Task 3：以 TDD 为 MainViewModel 添加检查、忽略、复位与取消

**Files:**
- Create: `tests/RemoteDesktopManager.Tests/FakeUpdateService.cs`
- Modify: `src/RemoteDesktopManager.App/ViewModels/MainViewModel.cs:15-140`
- Modify: `tests/RemoteDesktopManager.Tests/MainViewModelTests.cs`

- [ ] **Step 1：创建更新服务替身并补齐构造依赖**

创建 `FakeUpdateService.cs`：

```csharp
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Tests;

public sealed class FakeUpdateService : IUpdateService
{
    public UpdateCheckResult Result { get; set; } = UpdateCheckResult.Current();
    public int Calls { get; private set; }
    public TaskCompletionSource<object?>? Gate { get; set; }
    public CancellationToken LastToken { get; private set; }

    public async Task<UpdateCheckResult> CheckLatestAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastToken = cancellationToken;
        if (Gate is not null) await Gate.Task.WaitAsync(cancellationToken);
        return Result;
    }
}
```

把 `MainViewModelTests.CreateViewModel` 改为：

```csharp
private static MainViewModel CreateViewModel(
    AppData data,
    OnlineStatus probeStatus = OnlineStatus.Online,
    FakeUpdateService? updates = null) =>
    new(new FakeStore { Data = data }, new FixedProbe(probeStatus), new FakeCredentialService(),
        new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), updates ?? new FakeUpdateService());
```

所有直接 `new MainViewModel(...)` 的测试构造器末尾补 `new FakeUpdateService()`。

- [ ] **Step 2：写更新行为测试**

在 `MainViewModelTests` 添加辅助方法与测试：

```csharp
private static UpdateInfo Update(string version) => new(
    Version.Parse(version),
    $"RDP 管理器 {version}",
    "发布说明",
    DateTimeOffset.Parse("2026-07-28T01:00:00Z"),
    new Uri($"https://github.com/liuqihao166123/rdp-manager/releases/tag/v{version}"));

[Fact]
public async Task CheckForUpdatesAsync_AutomaticAvailableVersion_ReturnsInfoAndUpdatesSidebar()
{
    var info = Update("1.2.0");
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(info) };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 }, updates: updates);
    await vm.InitializeAsync();

    var shown = await vm.CheckForUpdatesAsync(manual: false);

    Assert.Same(info, shown);
    Assert.Equal("发现新版本 1.2.0", vm.UpdateLabel);
    Assert.True(vm.HasAvailableUpdate);
}

[Fact]
public async Task CheckForUpdatesAsync_AutomaticIgnoredVersion_DoesNotReturnDialogInfo()
{
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(Update("1.2.0")) };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0, IgnoredUpdateVersion = "1.2.0" }, updates: updates);
    await vm.InitializeAsync();

    var shown = await vm.CheckForUpdatesAsync(manual: false);

    Assert.Null(shown);
    Assert.True(vm.HasAvailableUpdate);
}

[Fact]
public async Task CheckForUpdatesAsync_ManualIgnoredVersionStillReturnsInfo()
{
    var info = Update("1.2.0");
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(info) };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0, IgnoredUpdateVersion = "1.2.0" }, updates: updates);
    await vm.InitializeAsync();

    Assert.Same(info, await vm.CheckForUpdatesAsync(manual: true));
}

[Fact]
public async Task CheckForUpdatesAsync_AutomaticFailureDoesNotReplaceNotice()
{
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Failure("网络失败") };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 }, updates: updates);
    await vm.InitializeAsync();
    var original = vm.Notice;

    await vm.CheckForUpdatesAsync(manual: false);

    Assert.Equal(original, vm.Notice);
    Assert.Equal("检测更新", vm.UpdateLabel);
}

[Fact]
public async Task CheckForUpdatesAsync_ManualFailureSetsNotice()
{
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Failure("网络失败") };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 }, updates: updates);
    await vm.InitializeAsync();

    await vm.CheckForUpdatesAsync(manual: true);

    Assert.Equal("网络失败", vm.Notice);
}

[Fact]
public async Task CheckForUpdatesAsync_ManualCurrentVersionReportsLatest()
{
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 });
    await vm.InitializeAsync();

    await vm.CheckForUpdatesAsync(manual: true);

    Assert.StartsWith("当前已是最新版", vm.Notice);
    Assert.Equal("当前已是最新版", vm.UpdateLabel);
}

[Fact]
public async Task CheckForUpdatesAsync_ConcurrentCallSendsOnlyOneRequest()
{
    var updates = new FakeUpdateService
    {
        Gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously)
    };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 }, updates: updates);
    await vm.InitializeAsync();

    var first = vm.CheckForUpdatesAsync(manual: true);
    var second = vm.CheckForUpdatesAsync(manual: true);
    Assert.Equal(1, updates.Calls);
    Assert.Null(await second);
    updates.Gate.SetResult(null);
    await first;
}

[Fact]
public async Task CancelBackgroundWork_CancelsPendingUpdateCheck()
{
    var updates = new FakeUpdateService
    {
        Gate = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously)
    };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0 }, updates: updates);
    await vm.InitializeAsync();
    var check = vm.CheckForUpdatesAsync(manual: false);

    vm.CancelBackgroundWork();
    await check;

    Assert.True(updates.LastToken.IsCancellationRequested);
    Assert.False(vm.IsCheckingForUpdates);
}
```

- [ ] **Step 3：运行测试确认红灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~MainViewModelTests"
```

Expected: 编译失败，提示构造器和更新属性/方法尚不存在。

- [ ] **Step 4：实现 ViewModel 状态和检查方法**

在 `MainViewModel` 增加：

```csharp
private readonly IUpdateService _updates;
private readonly SemaphoreSlim _updateGate = new(1, 1);
private readonly DispatcherTimer _updateLabelResetTimer;
private CancellationTokenSource? _updateCts;
private string _updateLabel = "检测更新";
private bool _isCheckingForUpdates;
private UpdateInfo? _availableUpdate;

public string UpdateLabel { get => _updateLabel; private set => SetProperty(ref _updateLabel, value); }
public bool IsCheckingForUpdates
{
    get => _isCheckingForUpdates;
    private set
    {
        if (!SetProperty(ref _isCheckingForUpdates, value)) return;
        OnPropertyChanged(nameof(CanCheckForUpdates));
    }
}
public bool CanCheckForUpdates => !IsCheckingForUpdates;
public bool HasAvailableUpdate => _availableUpdate is not null;
public UpdateInfo? AvailableUpdate => _availableUpdate;
public Version CurrentVersion { get; } = NormalizeVersion(
    typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0));
public string CurrentVersionText => VersionText(CurrentVersion);
```

构造器末尾增加 `IUpdateService updateService`，保存为 `_updates`，并初始化复位计时器：

```csharp
_updateLabelResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
_updateLabelResetTimer.Tick += (_, _) =>
{
    _updateLabelResetTimer.Stop();
    if (!HasAvailableUpdate && !IsCheckingForUpdates) UpdateLabel = "检测更新";
};
```

实现：

```csharp
public async Task<UpdateInfo?> CheckForUpdatesAsync(bool manual)
{
    if (!await _updateGate.WaitAsync(0)) return null;
    using var cts = new CancellationTokenSource();
    _updateCts = cts;
    IsCheckingForUpdates = true;
    _updateLabelResetTimer.Stop();
    UpdateLabel = "正在检测更新…";
    try
    {
        var result = await _updates.CheckLatestAsync(CurrentVersion, cts.Token);
        if (result.Status == UpdateCheckStatus.UpdateAvailable)
        {
            _availableUpdate = result.Update;
            OnPropertyChanged(nameof(AvailableUpdate));
            OnPropertyChanged(nameof(HasAvailableUpdate));
            UpdateLabel = $"发现新版本 {result.Update!.VersionText}";
            var ignored = string.Equals(_data.IgnoredUpdateVersion, result.Update.VersionText, StringComparison.Ordinal);
            return !manual && ignored ? null : result.Update;
        }

        if (result.Status == UpdateCheckStatus.UpToDate)
        {
            _availableUpdate = null;
            OnPropertyChanged(nameof(AvailableUpdate));
            OnPropertyChanged(nameof(HasAvailableUpdate));
            UpdateLabel = manual ? "当前已是最新版" : "检测更新";
            if (manual)
            {
                Notice = $"当前已是最新版（{CurrentVersionText}）。";
                _updateLabelResetTimer.Start();
            }
            return null;
        }

        UpdateLabel = "检测更新";
        if (manual) Notice = result.ErrorMessage ?? "检测更新失败，请稍后重试。";
        return null;
    }
    catch (OperationCanceledException) when (cts.IsCancellationRequested)
    {
        UpdateLabel = "检测更新";
        return null;
    }
    finally
    {
        IsCheckingForUpdates = false;
        if (ReferenceEquals(_updateCts, cts)) _updateCts = null;
        _updateGate.Release();
    }
}

public async Task IgnoreUpdateAsync(UpdateInfo update)
{
    _data.IgnoredUpdateVersion = update.VersionText;
    await SaveAsync();
    Notice = $"已忽略版本 {update.VersionText}；更高版本仍会提醒。";
}

private static Version NormalizeVersion(Version version) => new(
    version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

private static string VersionText(Version version) =>
    version.Revision > 0 ? version.ToString(4) : version.ToString(3);
```

`CancelBackgroundWork` 增加：

```csharp
_updateLabelResetTimer.Stop();
try { _updateCts?.Cancel(); } catch (ObjectDisposedException) { }
```

- [ ] **Step 5：补写忽略版本持久化与更高版本测试**

```csharp
[Fact]
public async Task IgnoreUpdateAsync_PersistsNormalizedVersion()
{
    var store = new FakeStore { Data = new AppData { AutoRefreshSeconds = 0 } };
    var vm = new MainViewModel(store, new FixedProbe(OnlineStatus.Online), new FakeCredentialService(),
        new NoopLauncher(), new DataExchangeService(new RdpFileCodec()), new FakeUpdateService());
    await vm.InitializeAsync();

    await vm.IgnoreUpdateAsync(Update("1.2.0"));

    Assert.Equal("1.2.0", store.Data.IgnoredUpdateVersion);
}

[Fact]
public async Task CheckForUpdatesAsync_HigherVersionIsNotBlockedByOlderIgnoredVersion()
{
    var info = Update("1.2.1");
    var updates = new FakeUpdateService { Result = UpdateCheckResult.Available(info) };
    var vm = CreateViewModel(new AppData { AutoRefreshSeconds = 0, IgnoredUpdateVersion = "1.2.0" }, updates: updates);
    await vm.InitializeAsync();

    Assert.Same(info, await vm.CheckForUpdatesAsync(manual: false));
}
```

- [ ] **Step 6：运行 MainViewModel 测试确认绿灯**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~MainViewModelTests"
```

Expected: 所有旧测试和新增更新测试通过。

- [ ] **Step 7：提交 ViewModel 行为**

```bash
git add src/RemoteDesktopManager.App/ViewModels/MainViewModel.cs tests/RemoteDesktopManager.Tests/MainViewModelTests.cs tests/RemoteDesktopManager.Tests/FakeUpdateService.cs
git commit -m "feat: 添加更新检查状态与忽略逻辑"
```

---

### Task 4：实现可信发布页执行边界、更新窗口和侧栏入口

**Files:**
- Create: `src/RemoteDesktopManager.App/UpdateReleasePageLauncher.cs`
- Create: `src/RemoteDesktopManager.App/UpdateWindow.xaml`
- Create: `src/RemoteDesktopManager.App/UpdateWindow.xaml.cs`
- Create: `tests/RemoteDesktopManager.Tests/UpdateReleasePageLauncherTests.cs`
- Modify: `src/RemoteDesktopManager.App/MainWindow.xaml:153-175`
- Modify: `src/RemoteDesktopManager.App/MainWindow.xaml.cs:1-36,111-128`

- [ ] **Step 1：先写发布页校验测试**

```csharp
using RemoteDesktopManager.App;

namespace RemoteDesktopManager.Tests;

public sealed class UpdateReleasePageLauncherTests
{
    [Theory]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0", true)]
    [InlineData("http://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0", false)]
    [InlineData("https://evil.example/liuqihao166123/rdp-manager/releases/tag/v1.2.0", false)]
    [InlineData("https://github.com/other/repository/releases/tag/v1.2.0", false)]
    public void IsTrusted_OnlyAcceptsTargetRepositoryHttpsRelease(string value, bool expected)
    {
        Assert.Equal(expected, UpdateReleasePageLauncher.IsTrusted(new Uri(value)));
    }
}
```

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~UpdateReleasePageLauncherTests"
```

Expected: 编译失败，类型尚不存在。

- [ ] **Step 2：实现安全启动器**

创建 `UpdateReleasePageLauncher.cs`：

```csharp
using System.Diagnostics;

namespace RemoteDesktopManager.App;

public static class UpdateReleasePageLauncher
{
    private const string TrustedPrefix = "/liuqihao166123/rdp-manager/releases/";

    public static bool IsTrusted(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith(TrustedPrefix, StringComparison.OrdinalIgnoreCase);

    public static void Open(Uri uri)
    {
        if (!IsTrusted(uri)) throw new InvalidOperationException("更新地址未通过安全校验。");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }
}
```

重跑上述测试，Expected: 全部通过且不会启动浏览器。

- [ ] **Step 3：创建更新详情窗口 code-behind**

创建 `UpdateWindow.xaml.cs`：

```csharp
using System.Windows;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App;

public enum UpdateWindowAction
{
    Later,
    OpenReleasePage,
    IgnoreVersion
}

public partial class UpdateWindow : Window
{
    public UpdateInfo Update { get; }
    public string CurrentVersionText { get; }
    public string LatestVersionText => Update.VersionText;
    public string ReleaseTitle => Update.Title;
    public string ReleaseNotesText => string.IsNullOrWhiteSpace(Update.ReleaseNotes)
        ? "此版本没有提供发布说明。"
        : Update.ReleaseNotes;
    public string PublishedAtText => Update.PublishedAt?.ToLocalTime().ToString("yyyy-MM-dd") ?? "未知";
    public string PublishedAtDisplay => $"发布日期：{PublishedAtText}";
    public UpdateWindowAction Action { get; private set; } = UpdateWindowAction.Later;

    public UpdateWindow(UpdateInfo update, string currentVersionText)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        Update = update;
        CurrentVersionText = currentVersionText;
        DataContext = this;
    }

    private void OpenRelease_OnClick(object sender, RoutedEventArgs e)
    {
        Action = UpdateWindowAction.OpenReleasePage;
        DialogResult = true;
    }

    private void Ignore_OnClick(object sender, RoutedEventArgs e)
    {
        Action = UpdateWindowAction.IgnoreVersion;
        DialogResult = true;
    }

    private void Later_OnClick(object sender, RoutedEventArgs e) => Close();
}
```

- [ ] **Step 4：创建完整对话框布局**

`UpdateWindow.xaml` 使用现有动态资源，结构固定如下：

```xml
<Window x:Class="RemoteDesktopManager.App.UpdateWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="发现新版本" Icon="/Assets/app-icon-v1.ico"
        Width="620" Height="560" MinWidth="520" MinHeight="460"
        WindowStartupLocation="CenterOwner" ShowInTaskbar="False"
        Background="{DynamicResource AppBackgroundBrush}"
        Foreground="{DynamicResource TextPrimaryBrush}">
    <Border BorderBrush="{DynamicResource BorderBrush}" BorderThickness="1">
        <Grid>
            <Grid.RowDefinitions><RowDefinition/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
            <ScrollViewer VerticalScrollBarVisibility="Auto">
                <StackPanel Margin="26">
                    <Border Width="48" Height="48" HorizontalAlignment="Left" CornerRadius="12"
                            Background="{DynamicResource AccentSubtleBrush}">
                        <TextBlock Text="&#xE896;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets"
                                   FontSize="22" Foreground="{DynamicResource AccentBrush}"
                                   HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Border>
                    <TextBlock Text="发现新版本" FontSize="22" FontWeight="SemiBold" Margin="0,14,0,4"/>
                    <TextBlock Text="可在 GitHub 查看发布详情并下载安装包。"
                               Foreground="{DynamicResource TextSecondaryBrush}"/>
                    <Grid Margin="0,20,0,16">
                        <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>
                        <Border Background="{DynamicResource SurfaceAltBrush}" CornerRadius="8" Padding="14" Margin="0,0,6,0">
                            <StackPanel><TextBlock Text="当前版本" Foreground="{DynamicResource TextSecondaryBrush}"/><TextBlock Text="{Binding CurrentVersionText}" FontSize="19" FontWeight="SemiBold" Margin="0,4,0,0"/></StackPanel>
                        </Border>
                        <Border Grid.Column="1" Background="{DynamicResource AccentSubtleBrush}" CornerRadius="8" Padding="14" Margin="6,0,0,0">
                            <StackPanel><TextBlock Text="最新版本" Foreground="{DynamicResource AccentBrush}"/><TextBlock Text="{Binding LatestVersionText}" FontSize="19" FontWeight="SemiBold" Foreground="{DynamicResource AccentBrush}" Margin="0,4,0,0"/></StackPanel>
                        </Border>
                    </Grid>
                    <TextBlock Text="{Binding ReleaseTitle}" FontSize="16" FontWeight="SemiBold" TextWrapping="Wrap"/>
                    <TextBlock Text="{Binding PublishedAtDisplay}" Margin="0,5,0,10" Foreground="{DynamicResource TextSecondaryBrush}"/>
                    <TextBox Text="{Binding ReleaseNotesText}" IsReadOnly="True" AcceptsReturn="True"
                             TextWrapping="Wrap" VerticalScrollBarVisibility="Auto" MinHeight="190"
                             MaxHeight="260" VerticalContentAlignment="Top"/>
                </StackPanel>
            </ScrollViewer>
            <Border Grid.Row="1" Background="{DynamicResource SurfaceAltBrush}" BorderBrush="{DynamicResource BorderBrush}" BorderThickness="0,1,0,0" Padding="20,14">
                <Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
                    <Button Content="忽略此版本" Click="Ignore_OnClick" HorizontalAlignment="Left"/>
                    <StackPanel Grid.Column="1" Orientation="Horizontal">
                        <Button Content="稍后提醒" Click="Later_OnClick"/>
                        <Button Content="打开发布页" Style="{StaticResource PrimaryButton}" Click="OpenRelease_OnClick" Margin="0"/>
                    </StackPanel>
                </Grid>
            </Border>
        </Grid>
    </Border>
</Window>
```

- [ ] **Step 5：在侧栏添加常驻入口**

在 `MainWindow.xaml` 的主题按钮后加入以下按钮；使用 `CanCheckForUpdates` 避免 converter，使用 DataTrigger 强调新版：

```xml
<Button Style="{StaticResource SidebarUtilityButton}" Click="CheckForUpdates_OnClick"
        IsEnabled="{Binding CanCheckForUpdates}" ToolTip="检查 GitHub 上的最新稳定版本">
    <Grid>
        <Grid.ColumnDefinitions><ColumnDefinition Width="28"/><ColumnDefinition/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
        <Border Width="22" Height="22" CornerRadius="6" Background="{DynamicResource SurfaceBrush}" VerticalAlignment="Center">
            <TextBlock Text="&#xE896;" FontSize="13" HorizontalAlignment="Center">
                <TextBlock.Style>
                    <Style TargetType="TextBlock" BasedOn="{StaticResource FluentIcon}">
                        <Setter Property="Foreground" Value="{DynamicResource TextPrimaryBrush}"/>
                        <Style.Triggers><DataTrigger Binding="{Binding HasAvailableUpdate}" Value="True"><Setter Property="Foreground" Value="{DynamicResource AccentBrush}"/></DataTrigger></Style.Triggers>
                    </Style>
                </TextBlock.Style>
            </TextBlock>
        </Border>
        <TextBlock Grid.Column="1" Text="{Binding UpdateLabel}" VerticalAlignment="Center">
            <TextBlock.Style><Style TargetType="TextBlock"><Style.Triggers><DataTrigger Binding="{Binding HasAvailableUpdate}" Value="True"><Setter Property="Foreground" Value="{DynamicResource AccentBrush}"/><Setter Property="FontWeight" Value="SemiBold"/></DataTrigger></Style.Triggers></Style></TextBlock.Style>
        </TextBlock>
        <TextBlock Grid.Column="2" Text="›" FontSize="19" Foreground="{DynamicResource TextTertiaryBrush}" VerticalAlignment="Center"/>
    </Grid>
</Button>
```

注意：同一元素不能同时设置 `Style` 属性与 `<TextBlock.Style>`。因此图标 `TextBlock` 最终只保留 `<TextBlock.Style>`，其 `BasedOn="{StaticResource FluentIcon}"` 承接字体样式。

- [ ] **Step 6：接入启动自动检查和手动交互**

在 `MainWindow.xaml.cs`：

```csharp
private async void Window_OnLoaded(object sender, RoutedEventArgs e)
{
    if (_initialized) return;
    _initialized = true;
    await RunAsync(_viewModel.InitializeAsync, "加载配置失败");
    App.ApplyThemePreference(_viewModel.Data.Theme);
    await CheckForUpdatesAndShowAsync(manual: false);
}

private async void CheckForUpdates_OnClick(object sender, RoutedEventArgs e)
    => await CheckForUpdatesAndShowAsync(manual: true);

private async Task CheckForUpdatesAndShowAsync(bool manual)
{
    try
    {
        var update = await _viewModel.CheckForUpdatesAsync(manual);
        if (update is null) return;
        var dialog = new UpdateWindow(update, _viewModel.CurrentVersionText) { Owner = this };
        dialog.ShowDialog();
        if (dialog.Action == UpdateWindowAction.IgnoreVersion)
            await _viewModel.IgnoreUpdateAsync(update);
        else if (dialog.Action == UpdateWindowAction.OpenReleasePage)
            UpdateReleasePageLauncher.Open(update.ReleasePage);
    }
    catch (OperationCanceledException)
    {
        // 窗口关闭时取消更新检查，不提示错误。
    }
    catch (Exception ex)
    {
        if (!manual) return;
        _viewModel.Notice = $"检测更新失败：{ex.Message}";
        ThemedMessageBox.Show(this, ex.Message, "检测更新失败",
            image: MessageBoxImage.Error, primaryText: "关闭", primaryGlyph: "");
    }
}
```

- [ ] **Step 7：构建并运行更新 UI 相关测试**

Run:

```powershell
.\.dotnet\dotnet.exe test .\tests\RemoteDesktopManager.Tests\RemoteDesktopManager.Tests.csproj --no-restore -c Debug --filter "FullyQualifiedName~Update|FullyQualifiedName~MainViewModelTests"
```

Expected: XAML 编译成功，相关测试全部通过。

- [ ] **Step 8：提交 UI 与执行边界**

```bash
git add src/RemoteDesktopManager.App/UpdateReleasePageLauncher.cs src/RemoteDesktopManager.App/UpdateWindow.xaml src/RemoteDesktopManager.App/UpdateWindow.xaml.cs src/RemoteDesktopManager.App/MainWindow.xaml src/RemoteDesktopManager.App/MainWindow.xaml.cs tests/RemoteDesktopManager.Tests/UpdateReleasePageLauncherTests.cs
git commit -m "feat: 添加检测更新入口与详情对话框"
```

---

### Task 5：注册更新服务并完成应用接线

**Files:**
- Modify: `src/RemoteDesktopManager.App/App.xaml.cs:1-44`

- [ ] **Step 1：在组合根注册共享 HttpClient 和服务**

在 `App.xaml.cs` 添加 `using RemoteDesktopManager.Infrastructure.Updates;`，并在服务注册处加入：

```csharp
var updateHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
services.AddSingleton(updateHttpClient);
services.AddSingleton<IUpdateService, GitHubUpdateService>();
```

`HttpClient` 为应用生命周期单例，不按请求创建和释放。`GitHubUpdateService` 通过该 8 秒超时产生的非调用方 `TaskCanceledException` 返回友好的超时结果。

- [ ] **Step 2：构建验证 DI 和所有构造器调用**

Run:

```powershell
.\.dotnet\dotnet.exe build .\RemoteDesktopManager.sln --no-restore -c Debug
```

Expected: 0 warnings，0 errors；遗漏的测试构造器会在此阶段被编译器定位并补入 `new FakeUpdateService()`。

- [ ] **Step 3：运行全量测试**

Run:

```powershell
.\.dotnet\dotnet.exe test .\RemoteDesktopManager.sln --no-restore -c Debug
```

Expected: 全部通过。

- [ ] **Step 4：提交 DI 接线**

```bash
git add src/RemoteDesktopManager.App/App.xaml.cs tests/RemoteDesktopManager.Tests/MainViewModelTests.cs
git commit -m "feat: 注册 GitHub 更新检查服务"
```

---

### Task 6：版本升级和 GitHub Release 自动发布

**Files:**
- Create: `scripts/verify-release-version.ps1`
- Create: `.github/workflows/release.yml`
- Modify: `src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj:16`
- Modify: `installer/RemoteDesktopManager.iss:2`

- [ ] **Step 1：创建版本一致性脚本**

创建 `scripts/verify-release-version.ps1`：

```powershell
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$ProjectPath = ".\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj",
    [string]$InstallerPath = ".\installer\RemoteDesktopManager.iss"
)

$ErrorActionPreference = "Stop"
if ($Tag -notmatch '^v(?<version>\d+\.\d+\.\d+)$') {
    throw "发布标签必须使用 v主版本.次版本.补丁 格式：$Tag"
}
$tagVersion = $Matches.version
[xml]$project = Get-Content -LiteralPath $ProjectPath
$projectVersion = [string]$project.Project.PropertyGroup.Version
$installerText = Get-Content -LiteralPath $InstallerPath -Raw
if ($installerText -notmatch '#define\s+MyAppVersion\s+"(?<version>\d+\.\d+\.\d+)"') {
    throw "无法从安装器脚本读取 MyAppVersion。"
}
$installerVersion = $Matches.version
if ($projectVersion -ne $tagVersion -or $installerVersion -ne $tagVersion) {
    throw "版本不一致：tag=$tagVersion, csproj=$projectVersion, installer=$installerVersion"
}
$assetName = "RDP-Manager-Setup-$tagVersion-x64.exe"
if ($env:GITHUB_OUTPUT) {
    "version=$tagVersion" | Out-File -FilePath $env:GITHUB_OUTPUT -Encoding utf8 -Append
    "asset_name=$assetName" | Out-File -FilePath $env:GITHUB_OUTPUT -Encoding utf8 -Append
}
Write-Host "版本校验通过：$tagVersion；安装包：$assetName"
```

- [ ] **Step 2：先验证错误版本会失败**

Run:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify-release-version.ps1 -Tag v9.9.9
```

Expected: exit code 1，错误包含 tag、csproj 和 installer 三个版本。

- [ ] **Step 3：将应用和安装器统一升级到 1.2.0**

修改为：

```xml
<Version>1.2.0</Version>
```

```iss
#define MyAppVersion "1.2.0"
```

Run:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify-release-version.ps1 -Tag v1.2.0
```

Expected: exit code 0，输出 `RDP-Manager-Setup-1.2.0-x64.exe`。

- [ ] **Step 4：创建 Release 工作流**

创建 `.github/workflows/release.yml`：

```yaml
name: Release

on:
  push:
    tags:
      - 'v*.*.*'

permissions:
  contents: write

jobs:
  build-release:
    runs-on: windows-latest
    steps:
      - name: Checkout
        uses: actions/checkout@v4

      - name: Set up .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 8.0.x

      - name: Verify release version
        id: version
        shell: pwsh
        run: .\scripts\verify-release-version.ps1 -Tag "${{ github.ref_name }}"

      - name: Build, test and publish
        shell: pwsh
        run: .\scripts\build.ps1 -Configuration Release -Publish

      - name: Install Inno Setup
        shell: pwsh
        run: choco install innosetup --no-progress -y

      - name: Build installer
        shell: pwsh
        run: '& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss'

      - name: Verify installer asset
        shell: pwsh
        run: |
          $path = ".\installer\Output\${{ steps.version.outputs.asset_name }}"
          if (-not (Test-Path $path)) { throw "安装包不存在：$path" }

      - name: Create GitHub Release
        uses: softprops/action-gh-release@v2
        with:
          files: installer/Output/${{ steps.version.outputs.asset_name }}
          generate_release_notes: true
          draft: false
          prerelease: false
```

- [ ] **Step 5：本地执行 Release 构建和安装器验证**

Run:

```powershell
.\scripts\build.ps1 -Configuration Release -Publish
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" .\installer\RemoteDesktopManager.iss
Test-Path .\installer\Output\RDP-Manager-Setup-1.2.0-x64.exe
```

Expected: 构建和全部测试通过，安装器编译成功，最后输出 `True`。

- [ ] **Step 6：提交发布自动化与版本升级**

```bash
git add scripts/verify-release-version.ps1 .github/workflows/release.yml src/RemoteDesktopManager.App/RemoteDesktopManager.App.csproj installer/RemoteDesktopManager.iss
git commit -m "ci: 自动发布 1.2.0 Windows 安装包"
```

---

### Task 7：文档、真实应用冒烟和最终验证

**Files:**
- Modify: `README.md:5-50`
- Modify: `CLAUDE.md`

- [ ] **Step 1：更新用户和维护文档**

README 功能列表新增：

```markdown
- 启动后静默检测 GitHub 最新稳定版本，也可从侧栏手动检测、查看发布说明或忽略当前版本
```

README 发布章节新增：

```markdown
发布新版本时，先同步修改应用项目和 Inno Setup 的版本号，再校验并推送同版本 tag：

```powershell
.\scripts\verify-release-version.ps1 -Tag v1.2.0
git tag v1.2.0
git push origin v1.2.0
```

GitHub Actions 会执行 Release 构建、测试、Inno Setup 打包，并把安装包上传到正式 GitHub Release。
```

README 安全边界新增：“应用只打开经过仓库域名和路径校验的 HTTPS Release 页面，不自动下载或执行安装包。”

CLAUDE.md 增加以下项目约束：

```markdown
- 检测更新通过固定仓库的 GitHub `/releases/latest` 获取正式稳定版本；启动自动检查失败必须静默，手动检查必须反馈。Release URL 在服务解析和浏览器执行前都要校验为目标仓库的 HTTPS 地址。客户端只打开发布页，不下载或执行安装包。
- 发布版本时保持 Git tag、`RemoteDesktopManager.App.csproj` 和 `installer/RemoteDesktopManager.iss` 三处版本一致；tag 推送会触发 Release 工作流并公开安装包，执行前必须单独确认。
```

- [ ] **Step 2：执行 Debug CI 等价验证**

Run:

```powershell
.\scripts\build.ps1 -Configuration Debug
```

Expected: restore、build、test 全部成功，0 warnings，0 errors。

- [ ] **Step 3：执行 Release 验证**

Run:

```powershell
.\scripts\build.ps1 -Configuration Release
```

Expected: Release 构建与全量测试通过。

- [ ] **Step 4：运行格式检查**

Run:

```powershell
.\.dotnet\dotnet.exe format .\RemoteDesktopManager.sln --no-restore --verify-no-changes
```

Expected: 新增和修改文件无格式问题。若只报告 CLAUDE.md 已记录的 `AssemblyInfo.cs` 或 `MainWindow.xaml.cs` 既有空格问题，原样记录；任何新增文件问题必须修复后重跑。

- [ ] **Step 5：运行真实应用做手动冒烟**

Run:

```powershell
.\.dotnet\dotnet.exe run --project .\src\RemoteDesktopManager.App\RemoteDesktopManager.App.csproj -c Debug
```

逐项验证：

1. 主窗口先正常显示和加载配置；
2. 左侧“检测更新”与自动刷新、主题按钮保持同一视觉体系；
3. 自动检查无更新或失败时不弹错误；
4. 手动检查明确显示失败、最新版或新版；
5. 更新详情窗口发布说明可滚动，三个操作均可键盘访问；
6. “稍后提醒”不写配置；
7. “忽略此版本”只写入 `ignoredUpdateVersion`，不改变连接或凭据；
8. “打开发布页”只打开目标 GitHub Release；
9. 关闭主窗口会取消未完成请求且不崩溃。

- [ ] **Step 6：检查最终差异和敏感信息**

Run:

```bash
git diff --check
git status --short
git diff main..HEAD --stat
git grep -n -i -E "password|credential|token|secret" -- .github scripts src tests
```

Expected: 无空白错误、无意外未跟踪文件、无硬编码令牌或凭据；`GITHUB_TOKEN` 仅由 Actions 隐式提供；`artifacts/`、`installer/Output/`、`.superpowers/` 均未跟踪。

- [ ] **Step 7：提交文档与最终修整**

```bash
git add README.md CLAUDE.md
git commit -m "docs: 说明检测更新与发布流程"
```

- [ ] **Step 8：请求代码审查并修复确认问题**

调用 `requesting-code-review` 技能审查 `main..feature/update-check`。对每项确认问题写失败测试、修复、重跑 Debug/Release 全量测试，并用独立提交记录。

---

## 完成后的集成边界

所有任务、代码审查、测试和真实应用冒烟完成后，调用 `finishing-a-development-branch` 技能，让用户选择合并、PR 或保留分支。

**不得在实施过程中自行创建或推送 `v1.2.0` tag。** 推 tag 会触发对外 GitHub Release 和安装包发布，属于外部且难逆操作，必须在代码合并后再次获得用户明确确认。
