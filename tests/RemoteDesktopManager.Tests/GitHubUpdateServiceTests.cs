using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Infrastructure.Updates;

namespace RemoteDesktopManager.Tests;

public sealed class GitHubUpdateServiceTests
{
    private const int MaxResponseBytes = 256 * 1024;

    [Fact]
    public async Task CheckLatestAsync_ReturnsReleaseAndSendsRequiredHeaders()
    {
        RequestSnapshot? requestSnapshot = null;
        using var httpClient = CreateHttpClient((request, _) =>
        {
            requestSnapshot = RequestSnapshot.From(request);
            return Task.FromResult(JsonResponse(ReleaseJson(
                tag: "v1.2.0",
                url: "https://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0",
                name: "RDP Manager 1.2.0",
                body: "Release notes",
                publishedAt: "2026-07-28T08:00:00Z")));
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 1, 9));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        var update = Assert.IsType<UpdateInfo>(result.Update);
        Assert.Equal(new Version(1, 2, 0, 0), update.Version);
        Assert.Equal("1.2.0", update.VersionText);
        Assert.Equal("RDP Manager 1.2.0", update.Title);
        Assert.Equal("Release notes", update.ReleaseNotes);
        Assert.Equal(DateTimeOffset.Parse("2026-07-28T08:00:00Z"), update.PublishedAt);
        Assert.Equal(
            new Uri("https://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0"),
            update.ReleasePage);

        var request = Assert.IsType<RequestSnapshot>(requestSnapshot);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(
            new Uri("https://api.github.com/repos/liuqihao166123/rdp-manager/releases/latest"),
            request.Uri);
        Assert.Contains(request.UserAgentProducts, product => product == "RemoteDesktopManager");
        Assert.Contains("application/vnd.github+json", request.AcceptMediaTypes);
        Assert.Equal("2022-11-28", request.ApiVersion);
    }

    [Theory]
    [InlineData("1.9.0", "1.10.0", UpdateCheckStatus.UpdateAvailable)]
    [InlineData("1.10.0", "1.10.0", UpdateCheckStatus.UpToDate)]
    [InlineData("1.10.0", "1.9.0", UpdateCheckStatus.UpToDate)]
    [InlineData("1.2.3.4", "1.2.3.5", UpdateCheckStatus.UpdateAvailable)]
    public async Task CheckLatestAsync_ComparesVersionsNumerically(
        string currentVersion,
        string releaseVersion,
        UpdateCheckStatus expectedStatus)
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            tag: releaseVersion,
            url: $"https://github.com/liuqihao166123/rdp-manager/releases/tag/v{releaseVersion}")));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(Version.Parse(currentVersion));

        Assert.Equal(expectedStatus, result.Status);
    }

    [Theory]
    [InlineData("http://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0")]
    [InlineData("https://github.com.evil.example/liuqihao166123/rdp-manager/releases/tag/v2.0.0")]
    [InlineData("https://github.com/liuqihao166123/another-repo/releases/tag/v2.0.0")]
    public async Task CheckLatestAsync_RejectsUntrustedReleaseUrl(string releaseUrl)
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson("2.0.0", releaseUrl)));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "地址");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CheckLatestAsync_RejectsNonStableRelease(bool draft, bool prerelease)
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0",
            draft: draft,
            prerelease: prerelease)));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "稳定版本");
    }

    [Theory]
    [InlineData("v")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4.5")]
    [InlineData("vv1.2.3")]
    [InlineData("V1.2.3")]
    [InlineData("1.a.3")]
    [InlineData("+1.2.3")]
    [InlineData(" 1.2.3")]
    [InlineData("999999999999999999999999.2.3")]
    public async Task CheckLatestAsync_RejectsInvalidTag(string tag)
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            tag,
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/test")));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "尚未发布")]
    [InlineData(HttpStatusCode.Forbidden, "请求受限")]
    [InlineData(HttpStatusCode.TooManyRequests, "请求受限")]
    public async Task CheckLatestAsync_MapsKnownHttpErrors(HttpStatusCode statusCode, string expectedMessage)
    {
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent("secret response body")
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, expectedMessage);
        Assert.DoesNotContain("secret", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckLatestAsync_MapsOtherHttpErrorWithoutExposingBody()
    {
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("sensitive server details")
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal("GitHub 更新服务暂时不可用（HTTP 500）。", result.ErrorMessage);
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    }

    [Fact]
    public async Task CheckLatestAsync_ReturnsFriendlyFailureForInvalidJson()
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse("{ invalid json"));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "解析");
    }

    [Theory]
    [InlineData("{\"html_url\":\"https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0\",\"name\":\"Release\",\"body\":\"Notes\",\"published_at\":\"2026-07-28T08:00:00Z\",\"draft\":false,\"prerelease\":false}")]
    [InlineData("{\"tag_name\":\"2.0.0\",\"name\":\"Release\",\"body\":\"Notes\",\"published_at\":\"2026-07-28T08:00:00Z\",\"draft\":false,\"prerelease\":false}")]
    [InlineData("{\"tag_name\":\"2.0.0\",\"html_url\":\"https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0\",\"name\":\"Release\",\"body\":\"Notes\",\"published_at\":\"2026-07-28T08:00:00Z\",\"prerelease\":false}")]
    public async Task CheckLatestAsync_ReturnsFriendlyFailureForMissingRequiredField(string json)
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(json));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task CheckLatestAsync_TruncatesLongReleaseNotes()
    {
        var body = new string('x', 20_001);
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0",
            body: body)));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        var update = Assert.IsType<UpdateInfo>(result.Update);
        Assert.Equal(20_000, update.ReleaseNotes.Length);
        Assert.Equal(new string('x', 19_999) + "…", update.ReleaseNotes);
    }

    [Fact]
    public async Task CheckLatestAsync_RejectsContentLengthOverLimit()
    {
        var response = JsonResponse("{}");
        response.Content.Headers.ContentLength = MaxResponseBytes + 1;
        using var httpClient = CreateHttpClient(_ => response);
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "过大");
    }

    [Fact]
    public async Task CheckLatestAsync_RejectsUnknownLengthStreamOverLimit()
    {
        var content = new StreamContent(new NonSeekableMemoryStream(new byte[MaxResponseBytes + 1]));
        content.Headers.ContentType = new("application/json");
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "过大");
    }

    [Fact]
    public async Task CheckLatestAsync_AcceptsValidJsonExactlyAtResponseLimit()
    {
        var emptyBodyPayload = ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0",
            body: string.Empty);
        var paddingLength = MaxResponseBytes - Encoding.UTF8.GetByteCount(emptyBodyPayload);
        Assert.True(paddingLength > 0);
        var payload = ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0",
            body: new string('x', paddingLength));
        Assert.Equal(MaxResponseBytes, Encoding.UTF8.GetByteCount(payload));
        using var httpClient = CreateHttpClient(_ => JsonResponse(payload));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
    }

    [Fact]
    public async Task CheckLatestAsync_MapsStreamIOExceptionAndDisposesResponseContentAndStream()
    {
        var stream = new ThrowingReadStream();
        var content = new TrackingStreamContent(stream);
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal("读取更新服务响应失败。", result.ErrorMessage);
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.True(content.IsDisposed);
        Assert.True(stream.IsDisposed);
    }

    [Fact]
    public async Task CheckLatestAsync_DisposesResponseContentAndStreamAfterSuccess()
    {
        var stream = new TrackingMemoryStream(Encoding.UTF8.GetBytes(ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0")));
        var content = new TrackingStreamContent(stream);
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(content.IsDisposed);
        Assert.True(stream.IsDisposed);
    }

    [Fact]
    public async Task CheckLatestAsync_PropagatesCallerCancellationDuringStreamRead()
    {
        var stream = new WaitingReadStream();
        using var content = new TrackingStreamContent(stream);
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        var service = new GitHubUpdateService(httpClient);
        using var cancellationSource = new CancellationTokenSource();

        var checkTask = service.CheckLatestAsync(new Version(1, 0, 0), cancellationSource.Token);
        await stream.ReadStarted;
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => checkTask);
    }

    [Fact]
    public async Task CheckLatestAsync_MapsHttpClientTimeout()
    {
        using var httpClient = CreateHttpClient(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable");
        });
        httpClient.Timeout = TimeSpan.FromMilliseconds(50);
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "超时");
    }

    [Fact]
    public async Task CheckLatestAsync_UsesResponseHeadersRead()
    {
        using var content = new BufferingForbiddenContent(Encoding.UTF8.GetBytes(ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0")));
        using var httpClient = CreateHttpClient(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
    }

    [Fact]
    public async Task CheckLatestAsync_PropagatesCallerCancellation()
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            "2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0")));
        var service = new GitHubUpdateService(httpClient);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.CheckLatestAsync(new Version(1, 0, 0), cancellationSource.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CheckLatestAsync_MapsNonCallerCancellationToTimeout(bool taskCanceledException)
    {
        using var httpClient = CreateHttpClient((_, _) => taskCanceledException
            ? Task.FromException<HttpResponseMessage>(new TaskCanceledException("simulated timeout"))
            : Task.FromException<HttpResponseMessage>(new OperationCanceledException("simulated timeout")));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "超时");
    }

    [Fact]
    public async Task CheckLatestAsync_MapsHttpRequestExceptionWithoutExposingDetails()
    {
        using var httpClient = CreateHttpClient((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("private transport details")));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        AssertFailureContains(result, "无法连接到 GitHub");
        Assert.DoesNotContain("private", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckLatestAsync_DefaultsNullBodyAndBlankName()
    {
        using var httpClient = CreateHttpClient(_ => JsonResponse(ReleaseJson(
            "v2.0.0",
            "https://github.com/liuqihao166123/rdp-manager/releases/tag/v2.0.0",
            name: "  ",
            body: null)));
        var service = new GitHubUpdateService(httpClient);

        var result = await service.CheckLatestAsync(new Version(1, 0, 0));

        var update = Assert.IsType<UpdateInfo>(result.Update);
        Assert.Equal("RDP 管理器 2.0.0", update.Title);
        Assert.Equal(string.Empty, update.ReleaseNotes);
    }

    private static void AssertFailureContains(UpdateCheckResult result, string expectedText)
    {
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains(expectedText, Assert.IsType<string>(result.ErrorMessage), StringComparison.Ordinal);
        Assert.Null(result.Update);
    }

    private static HttpClient CreateHttpClient(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) =>
        CreateHttpClient((request, _) => Task.FromResult(responseFactory(request)));

    private static HttpClient CreateHttpClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory) =>
        new(new StubHandler(responseFactory));

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private static string ReleaseJson(
        string tag,
        string url,
        string? name = "Release",
        string? body = "Notes",
        string publishedAt = "2026-07-28T08:00:00Z",
        bool draft = false,
        bool prerelease = false) => JsonSerializer.Serialize(new
        {
            tag_name = tag,
            html_url = url,
            name,
            body,
            published_at = publishedAt,
            draft,
            prerelease
        });

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => responseFactory(request, cancellationToken);
    }

    private sealed class TrackingMemoryStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class ThrowingReadStream : Stream
    {
        public bool IsDisposed { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("sensitive disk details"));

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class WaitingReadStream : Stream
    {
        private readonly TaskCompletionSource _readStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task ReadStarted => _readStarted.Task;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            _readStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class TrackingStreamContent(Stream stream) : HttpContent
    {
        public bool IsDisposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            throw new InvalidOperationException("Response content must not be buffered by HttpClient.");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(stream);

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
            if (disposing)
            {
                stream.Dispose();
            }
        }
    }

    private sealed class NonSeekableMemoryStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }

    private sealed class BufferingForbiddenContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("Response content must not be buffered by HttpClient.");

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }

    private sealed record RequestSnapshot(
        HttpMethod Method,
        Uri? Uri,
        string[] UserAgentProducts,
        string[] AcceptMediaTypes,
        string? ApiVersion)
    {
        public static RequestSnapshot From(HttpRequestMessage request) => new(
            request.Method,
            request.RequestUri,
            request.Headers.UserAgent.Select(value => value.Product?.Name ?? string.Empty).ToArray(),
            request.Headers.Accept.Select(value => value.MediaType ?? string.Empty).ToArray(),
            request.Headers.TryGetValues("X-GitHub-Api-Version", out var values) ? values.Single() : null);
    }
}
