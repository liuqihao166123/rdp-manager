namespace RemoteDesktopManager.App.ViewModels;

public sealed record GroupFilterItem(Guid? Id, string Name, bool IsAll = false, int Count = 0, string IconGlyph = "\uE8B7")
{
    public override string ToString() => Name;
}
