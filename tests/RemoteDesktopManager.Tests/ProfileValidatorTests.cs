using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.Tests;

public sealed class ProfileValidatorTests
{
    [Fact]
    public void Validate_RejectsRequiredFieldsAndInvalidPort()
    {
        var errors = ProfileValidator.Validate(new RemoteProfile { Name = " ", Host = "", Port = 0 });
        Assert.Contains(errors, e => e.Contains("名称"));
        Assert.Contains(errors, e => e.Contains("主机"));
        Assert.Contains(errors, e => e.Contains("端口"));
    }

    [Fact]
    public void NormalizeTags_TrimsAndDeduplicatesIgnoringCase()
    {
        var tags = ProfileValidator.NormalizeTags([" 生产 ", "PROD", "prod", ""]);
        Assert.Equal(["生产", "PROD"], tags);
    }
}
