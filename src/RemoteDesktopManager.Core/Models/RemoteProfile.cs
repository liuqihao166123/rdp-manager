namespace RemoteDesktopManager.Core.Models;

public sealed class RemoteProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 3389;
    public string Username { get; set; } = string.Empty;
    public Guid? GroupId { get; set; }
    public List<string> Tags { get; set; } = [];
    public string Notes { get; set; } = string.Empty;
    public RdpOptions Options { get; set; } = new();
    public List<RdpProperty> ExtraProperties { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public RemoteProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Host = Host,
        Port = Port,
        Username = Username,
        GroupId = GroupId,
        Tags = [.. Tags],
        Notes = Notes,
        Options = Options.Clone(),
        ExtraProperties = [.. ExtraProperties],
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
