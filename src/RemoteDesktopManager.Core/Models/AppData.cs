namespace RemoteDesktopManager.Core.Models;

public sealed class AppData
{
    public const int CurrentSchemaVersion = 1;
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public List<RemoteProfile> Profiles { get; set; } = [];
    public List<RemoteGroup> Groups { get; set; } = [];
    public string Theme { get; set; } = "System";
}
