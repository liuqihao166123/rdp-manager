using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RemoteDesktopManager.App;

public partial class ThemedMessageBoxWindow : Window
{
    private readonly MessageBoxResult _closeResult;

    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

    public ThemedMessageBoxWindow(
        Window owner,
        string message,
        string title,
        MessageBoxButton buttons,
        MessageBoxImage image,
        string? primaryText,
        string? secondaryText,
        string? cancelText,
        string? primaryGlyph,
        string? secondaryGlyph,
        bool destructive)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        DialogTitleText.Text = title;
        DialogMessageText.Text = message;
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);

        ConfigureIcon(image);
        _closeResult = ConfigureButtons(buttons, primaryText, secondaryText, cancelText, primaryGlyph, secondaryGlyph, destructive);
    }

    private void ConfigureIcon(MessageBoxImage image)
    {
        var (glyph, foregroundKey, backgroundKey) = image switch
        {
            MessageBoxImage.Error => ("×", "DangerBrush", "DangerSubtleBrush"),
            MessageBoxImage.Warning => ("!", "WarningBrush", "WarningSubtleBrush"),
            MessageBoxImage.Question => ("?", "AccentBrush", "AccentSubtleBrush"),
            _ => ("i", "AccentBrush", "AccentSubtleBrush")
        };

        IconText.Text = glyph;
        IconText.SetResourceReference(ForegroundProperty, foregroundKey);
        IconBadge.SetResourceReference(BackgroundProperty, backgroundKey);
    }

    private MessageBoxResult ConfigureButtons(
        MessageBoxButton buttons,
        string? primaryText,
        string? secondaryText,
        string? cancelText,
        string? primaryGlyph,
        string? secondaryGlyph,
        bool destructive)
    {
        primaryGlyph ??= "\uE73E";
        secondaryGlyph ??= "\uE711";

        switch (buttons)
        {
            case MessageBoxButton.OK:
                AddButton(primaryText ?? "确定", MessageBoxResult.OK, primaryGlyph, true, destructive);
                return MessageBoxResult.OK;
            case MessageBoxButton.OKCancel:
                AddButton(cancelText ?? "取消", MessageBoxResult.Cancel, "\uE711");
                AddButton(primaryText ?? "确定", MessageBoxResult.OK, primaryGlyph, true, destructive);
                return MessageBoxResult.Cancel;
            case MessageBoxButton.YesNo:
                AddButton(secondaryText ?? "取消", MessageBoxResult.No, secondaryGlyph);
                AddButton(primaryText ?? "确认", MessageBoxResult.Yes, primaryGlyph, true, destructive);
                return MessageBoxResult.No;
            default:
                AddButton(cancelText ?? "取消", MessageBoxResult.Cancel, "\uE711");
                AddButton(secondaryText ?? "否", MessageBoxResult.No, secondaryGlyph);
                AddButton(primaryText ?? "是", MessageBoxResult.Yes, primaryGlyph, true, destructive);
                return MessageBoxResult.Cancel;
        }
    }

    private void AddButton(string text, MessageBoxResult result, string glyph, bool isDefault = false, bool destructive = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock
        {
            Text = glyph,
            Margin = new Thickness(0, 0, 7, 0),
            Style = (Style)FindResource("DialogButtonIcon")
        });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });

        var button = new Button
        {
            Content = content,
            MinWidth = 96,
            MinHeight = 38,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(ButtonPanel.Children.Count == 0 ? 0 : 8, 0, 0, 0),
            IsDefault = isDefault
        };
        button.Style = (Style)FindResource(destructive ? "DangerButton" : isDefault ? "PrimaryButton" : typeof(Button));
        button.Click += (_, _) =>
        {
            Result = result;
            Close();
        };
        ButtonPanel.Children.Add(button);
    }

    private void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Result = _closeResult;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (Result == MessageBoxResult.None) Result = _closeResult;
        base.OnClosed(e);
    }
}
