using CommunityToolkit.Mvvm.ComponentModel;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.App.ViewModels;

public sealed class ProfileEditorViewModel : ObservableObject, IDisposable
{
    private string _tagsText;
    private string _rawPropertiesText;
    private char[] _password = Array.Empty<char>();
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

    public string NameText
    {
        get => Profile.Name;
        set
        {
            value ??= string.Empty;
            if (string.Equals(Profile.Name, value, StringComparison.Ordinal)) return;
            Profile.Name = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NameLengthText));
            OnPropertyChanged(nameof(IsNameTooLong));
            OnPropertyChanged(nameof(NameLimitMessage));
        }
    }

    public string NameLengthText => $"{NameText.Length}/{ProfileValidator.MaxNameLength}";
    public bool IsNameTooLong => NameText.Trim().Length > ProfileValidator.MaxNameLength;
    public string NameLimitMessage => IsNameTooLong
        ? $"连接名称最多 {ProfileValidator.MaxNameLength} 个字符，当前为 {NameText.Trim().Length} 个。"
        : string.Empty;

    public string TagsText
    {
        get => _tagsText;
        set
        {
            if (!SetProperty(ref _tagsText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TagsCountText));
            OnPropertyChanged(nameof(HasTagLimitError));
            OnPropertyChanged(nameof(TagLimitMessage));
        }
    }

    public string TagsCountText => $"{GetNormalizedEnteredTags().Count}/{ProfileValidator.MaxTagCount}";
    public bool HasTagLimitError
    {
        get
        {
            var tags = GetNormalizedEnteredTags();
            return tags.Count > ProfileValidator.MaxTagCount ||
                   tags.Any(tag => tag.Length > ProfileValidator.MaxTagLength);
        }
    }

    public string TagLimitMessage
    {
        get
        {
            var tags = GetNormalizedEnteredTags();
            var messages = new List<string>();
            if (tags.Count > ProfileValidator.MaxTagCount)
                messages.Add($"标签最多 {ProfileValidator.MaxTagCount} 个，当前为 {tags.Count} 个。");
            if (tags.Any(tag => tag.Length > ProfileValidator.MaxTagLength))
                messages.Add($"每个标签最多 {ProfileValidator.MaxTagLength} 个字符。");
            return string.Join(" ", messages);
        }
    }

    public string RawPropertiesText { get => _rawPropertiesText; set => SetProperty(ref _rawPropertiesText, value); }

    /// <summary>当前输入的密码字符数（不暴露明文），用于校验与判断是否有输入。</summary>
    public int PasswordLength => _password.Length;

    /// <summary>由密码框以 <see cref="char"/> 数组直接写入，避免创建不可清零的 <see cref="string"/> 明文副本。</summary>
    public void SetPassword(char[] password)
    {
        var previous = _password;
        _password = password ?? Array.Empty<char>();
        if (previous.Length > 0) Array.Clear(previous);
        if (!HadCredential && _password.Length > 0) SavePassword = true;
    }

    /// <summary>把输入的密码交给调用方（保存流程用完后应清零），随即清空内部引用。</summary>
    public char[] TakePassword()
    {
        var password = _password;
        _password = Array.Empty<char>();
        return password;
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

    /// <summary>清零内存中的密码字符数组；无论保存还是取消都必须调用。</summary>
    public void Dispose()
    {
        if (_password.Length > 0) Array.Clear(_password);
        _password = Array.Empty<char>();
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
        Profile.Tags = GetNormalizedEnteredTags();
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
        if (SavePassword && PasswordLength == 0) errors.Add(HadCredential ? "请输入新的密码，或取消“修改已保存的密码”。" : "请输入需要保存的密码。");
        return errors;
    }

    private List<string> GetNormalizedEnteredTags() => ProfileValidator.NormalizeTags(
        TagsText.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries));
}
