using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.Tests;

public sealed class ProfileEditorViewModelTests
{
    [Fact]
    public void NewProfile_TypingPasswordAutomaticallyEnablesSecureSave()
    {
        var viewModel = new ProfileEditorViewModel(null, [], false);
        Assert.False(viewModel.SavePassword);

        viewModel.SetPassword("secret".ToCharArray());

        Assert.True(viewModel.SavePassword);
        Assert.True(viewModel.IsPasswordInputEnabled);
    }

    [Fact]
    public void ExistingCredential_IsRetainedWithoutReenteringPassword()
    {
        var profile = new RemoteProfile { Name = "服务器", Host = "server", Username = "user" };
        var viewModel = new ProfileEditorViewModel(profile, [], true);

        Assert.False(viewModel.SavePassword);
        Assert.False(viewModel.IsPasswordInputEnabled);
        Assert.Empty(viewModel.PrepareForSave());
    }

    [Fact]
    public void ExistingCredential_RequiresPasswordOnlyWhenReplacingIt()
    {
        var profile = new RemoteProfile { Name = "服务器", Host = "server", Username = "user" };
        var viewModel = new ProfileEditorViewModel(profile, [], true) { SavePassword = true };

        Assert.Contains(viewModel.PrepareForSave(), error => error.Contains("新的密码"));
    }

    [Fact]
    public void LengthIndicatorsAndSaveValidation_ReportOverlongNameAndTags()
    {
        var viewModel = new ProfileEditorViewModel(null, [], false);
        viewModel.Profile.Host = "server";
        viewModel.NameText = new string('名', ProfileValidator.MaxNameLength + 1);
        viewModel.TagsText = new string('标', ProfileValidator.MaxTagLength + 1);

        Assert.True(viewModel.IsNameTooLong);
        Assert.True(viewModel.HasTagLimitError);
        Assert.Contains(ProfileValidator.MaxNameLength.ToString(), viewModel.NameLimitMessage);
        Assert.Contains(ProfileValidator.MaxTagLength.ToString(), viewModel.TagLimitMessage);
        Assert.Contains(viewModel.PrepareForSave(), error => error.Contains("名称不能超过"));
        Assert.Contains(viewModel.PrepareForSave(), error => error.Contains("每个标签不能超过"));
    }
}
