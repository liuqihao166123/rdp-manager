using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App.Converters;

public sealed class StatusTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        OnlineStatus.Checking => "◌ 检测中",
        OnlineStatus.Online => "● 在线",
        OnlineStatus.Offline => "○ 离线",
        OnlineStatus.Error => "⚠ 错误",
        _ => "— 未检测"
    };
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value switch
        {
            OnlineStatus.Online => "SuccessBrush",
            OnlineStatus.Offline or OnlineStatus.Error => "DangerBrush",
            OnlineStatus.Checking => "WarningBrush",
            _ => "TextSecondaryBrush"
        };
        return System.Windows.Application.Current.FindResource(key) as Brush ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusBackgroundBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value switch
        {
            OnlineStatus.Online => "SuccessSubtleBrush",
            OnlineStatus.Offline or OnlineStatus.Error => "DangerSubtleBrush",
            OnlineStatus.Checking => "WarningSubtleBrush",
            _ => "SurfaceAltBrush"
        };
        return System.Windows.Application.Current.FindResource(key) as Brush ?? Brushes.Transparent;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int count && count == 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
