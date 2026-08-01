namespace RemoteDesktopManager.Core.Models;

public sealed class AppData
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<RemoteProfile> Profiles { get; set; } = [];
    public List<RemoteGroup> Groups { get; set; } = [];
    /// <summary>界面主题：System / Light / Dark。深色是设计基线，故新配置默认深色；旧配置沿用文件中的值。</summary>
    public string Theme { get; set; } = "Dark";

    /// <summary>后台自动检测在线状态的间隔（秒）；0 表示关闭。旧配置缺此字段时使用默认值。</summary>
    public int AutoRefreshSeconds { get; set; } = 90;

    /// <summary>用户选择不再自动提醒的稳定版本；手动检测不受此值影响。</summary>
    public string? IgnoredUpdateVersion { get; set; }
}
