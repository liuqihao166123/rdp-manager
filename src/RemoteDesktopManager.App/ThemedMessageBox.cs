using System.Windows;

namespace RemoteDesktopManager.App;

public static class ThemedMessageBox
{
    public static MessageBoxResult Show(
        Window owner,
        string message,
        string title,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information,
        string? primaryText = null,
        string? secondaryText = null,
        string? cancelText = null,
        string? primaryGlyph = null,
        string? secondaryGlyph = null,
        bool destructive = false)
    {
        var dialog = new ThemedMessageBoxWindow(
            owner, message, title, buttons, image,
            primaryText, secondaryText, cancelText,
            primaryGlyph, secondaryGlyph, destructive);
        dialog.ShowDialog();
        return dialog.Result;
    }
}
