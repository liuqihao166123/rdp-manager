using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Tests;

public sealed class RemoteGroupTests
{
    [Fact]
    public void ToString_ReturnsDisplayName()
    {
        var group = new RemoteGroup { Name = "南国药都项目" };

        Assert.Equal("南国药都项目", group.ToString());
    }
}
