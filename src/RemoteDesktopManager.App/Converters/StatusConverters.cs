using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App.Converters;

public sealed class StatusTextConverter : IValueConverter
{
    // 只返回文字：状态圆点由卡片模板里的 Ellipse 单独绘制（带呼吸动画），
    // 这里再带一个 ● 会重复显示。
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        OnlineStatus.Checking => "检测中",
        OnlineStatus.Online => "在线",
        OnlineStatus.Offline => "离线",
        OnlineStatus.Error => "错误",
        _ => "未检测"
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

/// <summary>状态胶囊的描边色：与前景同色但更淡，离线时退回普通边框。</summary>
public sealed class StatusBorderBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value switch
        {
            OnlineStatus.Online => "SuccessSubtleBrush",
            OnlineStatus.Offline or OnlineStatus.Error => "DangerSubtleBrush",
            OnlineStatus.Checking => "WarningSubtleBrush",
            _ => "BorderBrush"
        };
        return System.Windows.Application.Current.FindResource(key) as Brush ?? Brushes.Transparent;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>离线主机整卡降低不透明度，让在线主机在网格里更突出。</summary>
public sealed class OfflineDimConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is OnlineStatus.Offline or OnlineStatus.Error ? 0.72 : 1.0;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>把分组的稳定色键映射为画刷，让侧栏每个分组有各自的识别色。</summary>
public sealed class GroupAccentBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value as string;
        if (string.IsNullOrEmpty(key)) key = "AccentBrush";
        return System.Windows.Application.Current.FindResource(key) as Brush
               ?? System.Windows.Application.Current.FindResource("AccentBrush") as Brush
               ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
