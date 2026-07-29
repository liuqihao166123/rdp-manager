using System.Diagnostics;

namespace RemoteDesktopManager.App;

public sealed class UpdateReleasePageLauncher
{
    private const string TrustedHost = "github.com";
    private const string TrustedPathPrefix = "/liuqihao166123/rdp-manager/releases/";

    public bool IsTrusted(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!uri.IsAbsoluteUri ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, TrustedHost, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !HasExactAuthority(uri))
        {
            return false;
        }

        return uri.AbsolutePath.StartsWith(TrustedPathPrefix, StringComparison.Ordinal) &&
               !uri.AbsolutePath.Contains('%');
    }

    public void Open(Uri uri)
    {
        if (!IsTrusted(uri))
            throw new InvalidOperationException("更新页面地址不受信任。");

        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private static bool HasExactAuthority(Uri uri)
    {
        var original = uri.OriginalString;
        var schemeSeparator = original.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator < 0) return false;

        var authorityStart = schemeSeparator + 3;
        var authorityEnd = original.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0) authorityEnd = original.Length;

        return original.AsSpan(authorityStart, authorityEnd - authorityStart)
            .Equals(TrustedHost, StringComparison.OrdinalIgnoreCase);
    }
}
