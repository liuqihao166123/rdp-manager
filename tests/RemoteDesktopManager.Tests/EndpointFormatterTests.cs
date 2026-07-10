using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.Tests;

public sealed class EndpointFormatterTests
{
    [Theory]
    [InlineData("Server01", 3389, "server01")]
    [InlineData("server01.example.com.", 3390, "server01.example.com:3390")]
    [InlineData("2001:db8::1", 3389, "[2001:db8::1]")]
    [InlineData("[2001:db8::1]", 3390, "[2001:db8::1]:3390")]
    public void Format_NormalizesHostAndPort(string host, int port, string expected) =>
        Assert.Equal(expected, EndpointFormatter.Format(host, port));

    [Theory]
    [InlineData("server01", "server01", 3389)]
    [InlineData("server01:3390", "server01", 3390)]
    [InlineData("[2001:db8::1]:3390", "2001:db8::1", 3390)]
    public void Parse_HandlesDnsAndIpv6(string value, string host, int port)
    {
        var parsed = EndpointFormatter.Parse(value);
        Assert.Equal(host, parsed.Host);
        Assert.Equal(port, parsed.Port);
    }
}
