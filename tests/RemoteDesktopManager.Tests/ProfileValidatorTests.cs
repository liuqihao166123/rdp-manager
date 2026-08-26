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

    [Fact]
    public void Validate_RejectsNotesBeyondLimit()
    {
        var profile = new RemoteProfile
        {
            Name = "连接",
            Host = "server",
            Notes = new string('备', ProfileValidator.MaxNotesLength + 1)
        };

        var errors = ProfileValidator.Validate(profile);

        Assert.Contains(errors, error => error.Contains($"备注不能超过 {ProfileValidator.MaxNotesLength}"));

        // 恰好等于上限时通过。
        profile.Notes = new string('备', ProfileValidator.MaxNotesLength);
        Assert.DoesNotContain(ProfileValidator.Validate(profile), error => error.Contains("备注"));
    }

    [Fact]
    public void Validate_RejectsDesktopDimensionsOutsideBounds()
    {
        var profile = new RemoteProfile
        {
            Name = "连接",
            Host = "server",
            Options = new RdpOptions
            {
                DesktopWidth = ProfileValidator.MinDesktopDimension - 1,
                DesktopHeight = ProfileValidator.MaxDesktopDimension + 1
            }
        };

        var errors = ProfileValidator.Validate(profile);

        Assert.Contains(errors, error => error.Contains("桌面宽度"));
        Assert.Contains(errors, error => error.Contains("桌面高度"));

        // 上下边界值本身有效。
        profile.Options.DesktopWidth = ProfileValidator.MinDesktopDimension;
        profile.Options.DesktopHeight = ProfileValidator.MaxDesktopDimension;
        Assert.DoesNotContain(ProfileValidator.Validate(profile), error => error.Contains("桌面"));
    }
}
