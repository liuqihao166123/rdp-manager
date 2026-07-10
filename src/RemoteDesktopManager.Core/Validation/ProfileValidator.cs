using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.Core.Validation;

public static class ProfileValidator
{
    public static IReadOnlyList<string> Validate(RemoteProfile profile)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.Name)) errors.Add("名称不能为空。");
        if (profile.Name.Trim().Length > 100) errors.Add("名称不能超过 100 个字符。");
        if (string.IsNullOrWhiteSpace(profile.Host)) errors.Add("主机地址不能为空。");
        if (profile.Host.Contains('\r') || profile.Host.Contains('\n')) errors.Add("主机地址格式无效。");
        if (profile.Port is < 1 or > 65535) errors.Add("端口必须在 1 到 65535 之间。");
        if (profile.Notes.Length > 2000) errors.Add("备注不能超过 2000 个字符。");
        if (profile.Options.DesktopWidth is < 200 or > 8192) errors.Add("桌面宽度必须在 200 到 8192 之间。");
        if (profile.Options.DesktopHeight is < 200 or > 8192) errors.Add("桌面高度必须在 200 到 8192 之间。");
        if (profile.ExtraProperties.Any(p => p.Type is not ('i' or 's' or 'b') || string.IsNullOrWhiteSpace(p.Name)))
            errors.Add("原始 RDP 属性格式无效。");
        return errors;
    }

    public static List<string> NormalizeTags(IEnumerable<string> tags) => tags
        .Select(t => t.Trim())
        .Where(t => t.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(20)
        .ToList();
}
