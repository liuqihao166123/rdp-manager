using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;

namespace RemoteDesktopManager.Tests;

public sealed class RdpFileCodecTests
{
    private readonly RdpFileCodec _codec = new();

    [Fact]
    public void ParseAndSerialize_RoundTripsKnownAndUnknownProperties()
    {
        const string input = "full address:s:[2001:db8::5]:3390\r\nusername:s:CONTOSO\\alex\r\nscreen mode id:i:1\r\nredirectclipboard:i:0\r\ncustom feature:s:keep-me\r\n";
        var profile = _codec.Parse(input, "IPv6 测试");

        Assert.Equal("2001:db8::5", profile.Host);
        Assert.Equal(3390, profile.Port);
        Assert.False(profile.Options.FullScreen);
        Assert.False(profile.Options.RedirectClipboard);
        Assert.Contains(profile.ExtraProperties, p => p.Name == "custom feature" && p.Value == "keep-me");

        var output = _codec.Serialize(profile);
        Assert.Contains("full address:s:[2001:db8::5]:3390", output);
        Assert.Contains("custom feature:s:keep-me", output);
    }

    [Fact]
    public void Parse_RequiresFullAddress() =>
        Assert.Throws<FormatException>(() => _codec.Parse("username:s:test"));

    [Fact]
    public void Serialize_DoesNotContainPassword()
    {
        var text = _codec.Serialize(new RemoteProfile { Name = "x", Host = "server", Username = "user" });
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
    }
}
