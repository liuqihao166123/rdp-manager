using System.Globalization;
using System.Text;
using RemoteDesktopManager.Core.Models;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Core.Validation;

namespace RemoteDesktopManager.Core.Rdp;

public sealed class RdpFileCodec : IRdpFileCodec
{
    private static readonly HashSet<string> KnownKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "full address", "username", "screen mode id", "desktopwidth", "desktopheight", "dynamic resolution",
        "use multimon", "selectedmonitors", "smart sizing", "redirectclipboard", "drivestoredirect",
        "redirectprinters", "redirectsmartcards", "audiomode", "audiocapturemode", "camerastoredirect",
        "usbdevicestoredirect", "devicestoredirect", "redirectcomports", "redirectwebauthn", "keyboardhook",
        "autoreconnection enabled", "bandwidthautodetect", "networkautodetect", "compression", "videoplaybackmode",
        "disable wallpaper", "allow font smoothing", "allow desktop composition", "disable menu anims",
        "disable themes", "disable full window drag", "administrative session", "enablecredsspsupport",
        "authentication level", "enablerdsaadauth", "gatewayhostname", "gatewayusagemethod",
        "promptcredentialonce", "alternate shell"
    };

    /// <summary>
    /// 凭据相关属性名；解析时不进入 ExtraProperties，序列化时从 ExtraProperties 中过滤掉，
    /// 确保密码等价物不会写入 JSON、备份或再导出的 RDP 文件。
    /// </summary>
    private static readonly HashSet<string> CredentialKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "password51", "password 51", "password50", "password 50", "savedpassword"
    };

    public RemoteProfile Parse(string text, string? suggestedName = null)
    {
        var properties = ParseProperties(text);
        if (!properties.TryGetValue("full address", out var endpoint) || string.IsNullOrWhiteSpace(endpoint.Value))
            throw new FormatException("RDP 文件缺少必需的 full address 属性。");

        var (host, port) = EndpointFormatter.Parse(endpoint.Value);
        var profile = new RemoteProfile
        {
            Name = string.IsNullOrWhiteSpace(suggestedName) ? host : suggestedName.Trim(),
            Host = host,
            Port = port,
            Username = GetString(properties, "username"),
            Options = new RdpOptions
            {
                FullScreen = GetInt(properties, "screen mode id", 2) == 2,
                DesktopWidth = GetNullableInt(properties, "desktopwidth"),
                DesktopHeight = GetNullableInt(properties, "desktopheight"),
                DynamicResolution = GetBool(properties, "dynamic resolution", true),
                UseMultimon = GetBool(properties, "use multimon"),
                SelectedMonitors = GetString(properties, "selectedmonitors"),
                SmartSizing = GetBool(properties, "smart sizing"),
                RedirectClipboard = GetBool(properties, "redirectclipboard", true),
                DrivesToRedirect = GetString(properties, "drivestoredirect"),
                RedirectPrinters = GetBool(properties, "redirectprinters"),
                RedirectSmartCards = GetBool(properties, "redirectsmartcards", true),
                AudioMode = GetInt(properties, "audiomode"),
                CaptureAudio = GetBool(properties, "audiocapturemode"),
                CamerasToRedirect = GetString(properties, "camerastoredirect"),
                UsbDevicesToRedirect = GetString(properties, "usbdevicestoredirect"),
                DevicesToRedirect = GetString(properties, "devicestoredirect"),
                RedirectComPorts = GetBool(properties, "redirectcomports"),
                RedirectWebAuthn = GetBool(properties, "redirectwebauthn", true),
                KeyboardHook = GetInt(properties, "keyboardhook", 2),
                AutoReconnect = GetBool(properties, "autoreconnection enabled", true),
                BandwidthAutoDetect = GetBool(properties, "bandwidthautodetect", true),
                NetworkAutoDetect = GetBool(properties, "networkautodetect", true),
                Compression = GetBool(properties, "compression", true),
                VideoPlaybackMode = GetBool(properties, "videoplaybackmode", true),
                DisableWallpaper = GetBool(properties, "disable wallpaper"),
                AllowFontSmoothing = GetBool(properties, "allow font smoothing", true),
                AllowDesktopComposition = GetBool(properties, "allow desktop composition", true),
                DisableMenuAnimations = GetBool(properties, "disable menu anims"),
                DisableThemes = GetBool(properties, "disable themes"),
                DisableFullWindowDrag = GetBool(properties, "disable full window drag"),
                AdminSession = GetBool(properties, "administrative session"),
                EnableCredSsp = GetBool(properties, "enablecredsspsupport", true),
                AuthenticationLevel = GetInt(properties, "authentication level", 2),
                EnableEntraAuthentication = GetBool(properties, "enablerdsaadauth"),
                GatewayHost = GetString(properties, "gatewayhostname"),
                GatewayUsageMethod = GetInt(properties, "gatewayusagemethod"),
                PromptCredentialOnce = GetBool(properties, "promptcredentialonce", true),
                AlternateShell = GetString(properties, "alternate shell")
            },
            ExtraProperties = properties.Values.Where(p => !KnownKeys.Contains(p.Name) && !CredentialKeys.Contains(p.Name)).ToList()
        };
        return profile;
    }

    public string Serialize(RemoteProfile profile)
    {
        var options = profile.Options;
        var lines = new List<RdpProperty>
        {
            S("full address", EndpointFormatter.Format(profile.Host, profile.Port)),
            S("username", profile.Username),
            I("screen mode id", options.FullScreen ? 2 : 1),
            I("dynamic resolution", options.DynamicResolution), I("use multimon", options.UseMultimon),
            S("selectedmonitors", options.SelectedMonitors), I("smart sizing", options.SmartSizing),
            I("redirectclipboard", options.RedirectClipboard), S("drivestoredirect", options.DrivesToRedirect),
            I("redirectprinters", options.RedirectPrinters), I("redirectsmartcards", options.RedirectSmartCards),
            I("audiomode", options.AudioMode), I("audiocapturemode", options.CaptureAudio),
            S("camerastoredirect", options.CamerasToRedirect), S("usbdevicestoredirect", options.UsbDevicesToRedirect),
            S("devicestoredirect", options.DevicesToRedirect), I("redirectcomports", options.RedirectComPorts),
            I("redirectwebauthn", options.RedirectWebAuthn), I("keyboardhook", options.KeyboardHook),
            I("autoreconnection enabled", options.AutoReconnect), I("bandwidthautodetect", options.BandwidthAutoDetect),
            I("networkautodetect", options.NetworkAutoDetect), I("compression", options.Compression),
            I("videoplaybackmode", options.VideoPlaybackMode), I("disable wallpaper", options.DisableWallpaper),
            I("allow font smoothing", options.AllowFontSmoothing), I("allow desktop composition", options.AllowDesktopComposition),
            I("disable menu anims", options.DisableMenuAnimations), I("disable themes", options.DisableThemes),
            I("disable full window drag", options.DisableFullWindowDrag), I("administrative session", options.AdminSession),
            I("enablecredsspsupport", options.EnableCredSsp), I("authentication level", options.AuthenticationLevel),
            I("enablerdsaadauth", options.EnableEntraAuthentication), S("gatewayhostname", options.GatewayHost),
            I("gatewayusagemethod", options.GatewayUsageMethod), I("promptcredentialonce", options.PromptCredentialOnce),
            S("alternate shell", options.AlternateShell)
        };
        if (options.DesktopWidth.HasValue) lines.Add(I("desktopwidth", options.DesktopWidth.Value));
        if (options.DesktopHeight.HasValue) lines.Add(I("desktopheight", options.DesktopHeight.Value));

        var extras = profile.ExtraProperties
            .Where(p => !KnownKeys.Contains(p.Name) && !CredentialKeys.Contains(p.Name))
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Last());
        lines.AddRange(extras);

        var builder = new StringBuilder();
        foreach (var property in lines.Where(p => p.Type != 's' || !string.IsNullOrEmpty(p.Value)))
            builder.Append(property.Name).Append(':').Append(property.Type).Append(':').Append(property.Value).Append("\r\n");
        return builder.ToString();
    }

    public static List<RdpProperty> ParseRawProperties(string text) => ParseProperties(text).Values.ToList();

    private static Dictionary<string, RdpProperty> ParseProperties(string text)
    {
        var result = new Dictionary<string, RdpProperty>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            var first = line.IndexOf(':');
            var second = first < 0 ? -1 : line.IndexOf(':', first + 1);
            if (first <= 0 || second != first + 2 || line[first + 1] is not ('i' or 's' or 'b'))
                throw new FormatException($"无效的 RDP 属性：{line}");
            var name = line[..first].Trim();
            result[name] = new RdpProperty(name, line[first + 1], line[(second + 1)..]);
        }
        return result;
    }

    private static int GetInt(IReadOnlyDictionary<string, RdpProperty> values, string key, int fallback = 0) =>
        values.TryGetValue(key, out var value) && int.TryParse(value.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    private static int? GetNullableInt(IReadOnlyDictionary<string, RdpProperty> values, string key) =>
        values.TryGetValue(key, out var value) && int.TryParse(value.Value, out var parsed) ? parsed : null;
    private static bool GetBool(IReadOnlyDictionary<string, RdpProperty> values, string key, bool fallback = false) =>
        values.TryGetValue(key, out _) ? GetInt(values, key) == 1 : fallback;
    private static string GetString(IReadOnlyDictionary<string, RdpProperty> values, string key) => values.TryGetValue(key, out var value) ? value.Value : string.Empty;
    private static RdpProperty I(string name, bool value) => I(name, value ? 1 : 0);
    private static RdpProperty I(string name, int value) => new(name, 'i', value.ToString(CultureInfo.InvariantCulture));
    private static RdpProperty S(string name, string value) => new(name, 's', value ?? string.Empty);
}
