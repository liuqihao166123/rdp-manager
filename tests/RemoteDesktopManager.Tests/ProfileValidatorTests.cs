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

    [Fact]
    public void Validate_RejectsOverlongNameAndTagLimits()
    {
        var profile = new RemoteProfile
        {
            Name = new string('名', ProfileValidator.MaxNameLength + 1),
            Host = "server",
            Tags =
            [
                .. Enumerable.Range(1, ProfileValidator.MaxTagCount)
                    .Select(index => $"标签{index}"),
                new string('标', ProfileValidator.MaxTagLength + 1)
            ]
        };

        var errors = ProfileValidator.Validate(profile);

        Assert.Contains(errors, error => error.Contains($"名称不能超过 {ProfileValidator.MaxNameLength}"));
        Assert.Contains(errors, error => error.Contains($"标签不能超过 {ProfileValidator.MaxTagCount}"));
        Assert.Contains(errors, error => error.Contains($"每个标签不能超过 {ProfileValidator.MaxTagLength}"));
    }
}
