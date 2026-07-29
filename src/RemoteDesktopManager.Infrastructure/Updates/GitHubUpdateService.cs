using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;

namespace RemoteDesktopManager.Infrastructure.Updates;

public sealed class GitHubUpdateService(HttpClient httpClient) : IUpdateService
{
    private const int MaxResponseBytes = 256 * 1024;
    private const int MaxReleaseNotesCharacters = 20_000;
    private const string RepositoryOwner = "liuqihao166123";
    private const string RepositoryName = "rdp-manager";
    private const string GitHubHost = "github.com";
    private static readonly string ReleasePathPrefix =
        $"/{RepositoryOwner}/{RepositoryName}/releases/";
    private static readonly Uri LatestReleaseUri =
        new($"https://api.github.com/repos/{RepositoryOwner}/{RepositoryName}/releases/latest");

    public async Task<UpdateCheckResult> CheckLatestAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseUri);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RemoteDesktopManager", "1.0"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                return MapHttpFailure(response.StatusCode);
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return ResponseTooLarge();
            }

            var payload = await ReadResponseAsync(response.Content, cancellationToken);
            if (payload is null)
            {
                return ResponseTooLarge();
            }

            var release = JsonSerializer.Deserialize<ReleasePayload>(payload);
            if (release is null ||
                string.IsNullOrEmpty(release.TagName) ||
                string.IsNullOrEmpty(release.HtmlUrl) ||
                release.Draft is null ||
                release.Prerelease is null)
            {
                return UpdateCheckResult.Failure("GitHub 发布信息缺少必填字段。");
            }

            return CreateResult(release, currentVersion);
        }
        catch (JsonException)
        {
            return UpdateCheckResult.Failure("无法解析 GitHub 发布信息。");
        }
        catch (HttpRequestException)
        {
            return UpdateCheckResult.Failure("无法连接到 GitHub，请稍后重试。");
        }
        catch (IOException)
        {
            return UpdateCheckResult.Failure("读取更新服务响应失败。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return UpdateCheckResult.Failure("连接 GitHub 超时，请稍后重试。");
        }
    }

    private static UpdateCheckResult CreateResult(ReleasePayload release, Version currentVersion)
    {
        if (release.Draft is true || release.Prerelease is true)
        {
            return UpdateCheckResult.Failure("GitHub 返回的发布不是稳定版本。");
        }

        if (!TryParseReleaseVersion(release.TagName, out var releaseVersion))
        {
            return UpdateCheckResult.Failure("GitHub 发布版本号无效。");
        }

        if (!TryValidateReleaseUri(release.HtmlUrl, out var releaseUri))
        {
            return UpdateCheckResult.Failure("GitHub 发布地址无效。");
        }

        if (releaseVersion <= NormalizeVersion(currentVersion))
        {
            return UpdateCheckResult.Current();
        }

        var versionText = releaseVersion.Revision > 0
            ? releaseVersion.ToString(4)
            : releaseVersion.ToString(3);
        var title = string.IsNullOrWhiteSpace(release.Name)
            ? $"RDP 管理器 {versionText}"
            : release.Name;
        var notes = release.Body ?? string.Empty;
        if (notes.Length > MaxReleaseNotesCharacters)
        {
            notes = notes[..(MaxReleaseNotesCharacters - 1)] + "…";
        }

        return UpdateCheckResult.Available(new UpdateInfo(
            releaseVersion,
            title,
            notes,
            release.PublishedAt,
            releaseUri));
    }

    private static async Task<byte[]?> ReadResponseAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream(
            content.Headers.ContentLength is long contentLength ? (int)contentLength : 0);
        var chunk = new byte[8192];

        while (true)
        {
            var bytesRead = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
            if (bytesRead == 0)
            {
                return buffer.ToArray();
            }

            if (buffer.Length + bytesRead > MaxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, bytesRead);
        }
    }

    private static bool TryParseReleaseVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        if (string.IsNullOrEmpty(tagName))
        {
            return false;
        }

        var text = tagName[0] == 'v' ? tagName[1..] : tagName;
        var parts = text.Split('.');
        if (parts.Length is not (3 or 4))
        {
            return false;
        }

        var numbers = new int[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(
                parts[index],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out numbers[index]))
            {
                return false;
            }
        }

        version = new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    private static Version NormalizeVersion(Version version) => new(
        version.Major,
        version.Minor,
        Math.Max(0, version.Build),
        Math.Max(0, version.Revision));

    private static bool TryValidateReleaseUri(string? value, out Uri releaseUri)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out releaseUri!) ||
            releaseUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(releaseUri.Host, GitHubHost, StringComparison.OrdinalIgnoreCase) ||
            !releaseUri.AbsolutePath.StartsWith(ReleasePathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            releaseUri = null!;
            return false;
        }

        return true;
    }

    private static UpdateCheckResult MapHttpFailure(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.NotFound => UpdateCheckResult.Failure("GitHub 上尚未发布稳定版本。"),
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
            UpdateCheckResult.Failure("GitHub 更新请求受限，请稍后重试。"),
        _ => UpdateCheckResult.Failure(
            $"GitHub 更新服务暂时不可用（HTTP {(int)statusCode}）。")
    };

    private static UpdateCheckResult ResponseTooLarge() =>
        UpdateCheckResult.Failure("GitHub 发布信息过大，无法安全处理。");

    private sealed record ReleasePayload(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] string? HtmlUrl,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("body")] string? Body,
        [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt,
        [property: JsonPropertyName("draft")] bool? Draft,
        [property: JsonPropertyName("prerelease")] bool? Prerelease);
}
