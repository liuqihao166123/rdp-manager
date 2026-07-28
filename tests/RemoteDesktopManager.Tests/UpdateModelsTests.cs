using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Tests;

public sealed class UpdateModelsTests
{
    [Theory]
    [InlineData(1, 2, -1, -1, "1.2")]
    [InlineData(1, 2, 0, -1, "1.2.0")]
    [InlineData(1, 2, 0, 1, "1.2.0.1")]
    public void VersionText_FormatsOnlyAvailableVersionParts(
        int major,
        int minor,
        int build,
        int revision,
        string expected)
    {
        var version = revision >= 0
            ? new Version(major, minor, build, revision)
            : build >= 0
                ? new Version(major, minor, build)
                : new Version(major, minor);
        var update = CreateUpdate(version);

        Assert.Equal(expected, update.VersionText);
    }

    public static TheoryData<UpdateCheckStatus, UpdateInfo?, string?> ContradictoryResults => new()
    {
        { UpdateCheckStatus.UpdateAvailable, null, null },
        { UpdateCheckStatus.UpToDate, CreateUpdate(new Version(1, 2)), null },
        { UpdateCheckStatus.UpToDate, null, "unexpected" },
        { UpdateCheckStatus.Failed, null, null },
        { UpdateCheckStatus.Failed, null, string.Empty },
        { UpdateCheckStatus.Failed, null, " " }
    };

    [Theory]
    [MemberData(nameof(ContradictoryResults))]
    public void DirectConstruction_WithContradictoryState_IsUnavailable(
        UpdateCheckStatus status,
        UpdateInfo? update,
        string? errorMessage)
    {
        Assert.Throws<MissingMethodException>(() => Activator.CreateInstance(
            typeof(UpdateCheckResult),
            [status, update, errorMessage]));
    }

    [Fact]
    public void Available_NullUpdate_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => UpdateCheckResult.Available(null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Failure_NullOrWhiteSpaceMessage_ThrowsArgumentException(string? message)
    {
        Assert.ThrowsAny<ArgumentException>(() => UpdateCheckResult.Failure(message!));
    }

    private static UpdateInfo CreateUpdate(Version version) => new(
        version,
        "Release",
        "Notes",
        null,
        new Uri("https://example.com/releases/1.2.0"));
}
