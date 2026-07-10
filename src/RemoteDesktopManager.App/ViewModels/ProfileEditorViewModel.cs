using CommunityToolkit.Mvvm.ComponentModel;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.App.ViewModels;

public sealed class ProfileEditorViewModel : ObservableObject
{
    private string _tagsText;
    private string _rawPropertiesText;
    private string _password = string.Empty;
    private bool _savePassword;

    public RemoteProfile Profile { get; }
    public IReadOnlyList<RemoteGroup> Groups { get; }
    public bool IsNew { get; }
    public bool HadCredential { get; }
    public string WindowTitle => IsNew ? "新增远程桌面" : "编辑远程桌面";
    public string CredentialHint => HadCredential
        ? "● 已在 Windows 凭据管理器中保存密码。保持下方选项关闭即可继续使用，无需重新输入。"
        : "尚未保存密码。输入密码后将自动启用安全保存。";
    public string CredentialActionLabel => HadCredential ? "修改已保存的密码" : "将密码安全保存到 Windows 凭据管理器";
    public bool IsPasswordInputEnabled => !HadCredential || SavePassword;

    public string TagsText { get => _tagsText; set => SetProperty(ref _tagsText, value); }
    public string RawPropertiesText { get => _rawPropertiesText; set => SetProperty(ref _rawPropertiesText, value); }
    public string Password
    {
        get => _password;
        set
        {
            if (!SetProperty(ref _password, value)) return;
            if (!HadCredential && value.Length > 0) SavePassword = true;
        }
    }
    public bool SavePassword
    {
        get => _savePassword;
        set
        {
            if (!SetProperty(ref _savePassword, value)) return;
            OnPropertyChanged(nameof(IsPasswordInputEnabled));
        }
    }

    public ProfileEditorViewModel(RemoteProfile? source, IReadOnlyList<RemoteGroup> groups, bool hadCredential)
    {
        IsNew = source is null;
        HadCredential = hadCredential;
        Profile = source?.Clone() ?? new RemoteProfile();
        Groups = groups;
        _tagsText = string.Join(", ", Profile.Tags);
        _rawPropertiesText = string.Join(Environment.NewLine, Profile.ExtraProperties.Select(p => $"{p.Name}:{p.Type}:{p.Value}"));
    }

    public IReadOnlyList<string> PrepareForSave()
    {
        Profile.Tags = ProfileValidator.NormalizeTags(TagsText.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries));
        try
        {
            Profile.ExtraProperties = string.IsNullOrWhiteSpace(RawPropertiesText)
                ? []
                : RdpFileCodec.ParseRawProperties(RawPropertiesText);
        }
        catch (FormatException ex)
        {
            return [ex.Message];
        }
        var errors = ProfileValidator.Validate(Profile).ToList();
        if (SavePassword && string.IsNullOrWhiteSpace(Profile.Username)) errors.Add("保存密码前请填写用户名。");
        if (SavePassword && string.IsNullOrEmpty(Password)) errors.Add(HadCredential ? "请输入新的密码，或取消“修改已保存的密码”。" : "请输入需要保存的密码。");
        return errors;
    }
}
