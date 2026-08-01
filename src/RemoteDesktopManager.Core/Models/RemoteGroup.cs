namespace RemoteDesktopManager.Core.Models;

public sealed class RemoteGroup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;

    public override string ToString() => Name;
}
