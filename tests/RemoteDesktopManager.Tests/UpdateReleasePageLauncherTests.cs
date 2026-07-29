using RemoteDesktopManager.App;

namespace RemoteDesktopManager.Tests;

public sealed class UpdateReleasePageLauncherTests
{
    private readonly UpdateReleasePageLauncher _launcher = new();

    [Theory]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/latest")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/tag/v1.2.0")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/?page=2#releases")]
    public void IsTrusted_AcceptsReleasePagesForConfiguredRepository(string address)
    {
        Assert.True(_launcher.IsTrusted(new Uri(address)));
    }

    [Theory]
    [InlineData("http://github.com/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://www.github.com/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com.evil.example/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com/other/rdp-manager/releases/")]
    [InlineData("https://github.com/liuqihao166123/other/releases/")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases-evil/")]
    [InlineData("https://user@github.com/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com:444/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com:443/liuqihao166123/rdp-manager/releases/")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/%2freleases/")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases%2fevil/")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases%2f/latest")]
    [InlineData("https://github.com/liuqihao166123/rdp-manager/releases/tag%2f..%2fevil")]
    public void IsTrusted_RejectsUntrustedOrAmbiguousAddresses(string address)
    {
        Assert.False(_launcher.IsTrusted(new Uri(address)));
    }
}
