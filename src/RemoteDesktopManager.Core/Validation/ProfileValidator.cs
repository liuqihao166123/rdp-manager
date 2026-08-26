using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Core.Validation;

public static class ProfileValidator
{
    public const int MaxNameLength = 50;
    public const int MaxTagCount = 20;
    public const int MaxTagLength = 20;
    public const int MaxNotesLength = 2000;
    public const int MinDesktopDimension = 200;
    public const int MaxDesktopDimension = 8192;

    public static IReadOnlyList<string> Validate(RemoteProfile profile)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.Name)) errors.Add("名称不能为空。");
        if (profile.Name.Trim().Length > MaxNameLength) errors.Add($"名称不能超过 {MaxNameLength} 个字符。");
        if (string.IsNullOrWhiteSpace(profile.Host)) errors.Add("主机地址不能为空。");
        if (profile.Host.Contains('\r') || profile.Host.Contains('\n')) errors.Add("主机地址格式无效。");
        if (profile.Port is < 1 or > 65535) errors.Add("端口必须在 1 到 65535 之间。");
        if (profile.Notes.Length > MaxNotesLength) errors.Add($"备注不能超过 {MaxNotesLength} 个字符。");
        if (profile.Tags.Count > MaxTagCount) errors.Add($"标签不能超过 {MaxTagCount} 个。");
        if (profile.Tags.Any(tag => tag.Length > MaxTagLength)) errors.Add($"每个标签不能超过 {MaxTagLength} 个字符。");
        if (profile.Options.DesktopWidth is < MinDesktopDimension or > MaxDesktopDimension) errors.Add($"桌面宽度必须在 {MinDesktopDimension} 到 {MaxDesktopDimension} 之间。");
        if (profile.Options.DesktopHeight is < MinDesktopDimension or > MaxDesktopDimension) errors.Add($"桌面高度必须在 {MinDesktopDimension} 到 {MaxDesktopDimension} 之间。");
        if (profile.ExtraProperties.Any(p => p.Type is not ('i' or 's' or 'b') || string.IsNullOrWhiteSpace(p.Name)))
            errors.Add("原始 RDP 属性格式无效。");
        return errors;
    }

    public static List<string> NormalizeTags(IEnumerable<string> tags) => tags
        .Select(t => t.Trim())
        .Where(t => t.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
}
