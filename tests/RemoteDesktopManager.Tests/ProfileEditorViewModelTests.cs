using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Models;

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
}
