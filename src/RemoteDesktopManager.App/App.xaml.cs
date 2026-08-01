using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using RemoteDesktopManager.App.ViewModels;
using RemoteDesktopManager.Core.Rdp;
using RemoteDesktopManager.Core.Services;
using RemoteDesktopManager.Infrastructure.Exchange;
using RemoteDesktopManager.Infrastructure.Network;
using RemoteDesktopManager.Infrastructure.Rdp;
using RemoteDesktopManager.Infrastructure.Security;
using RemoteDesktopManager.Infrastructure.Storage;
using RemoteDesktopManager.Infrastructure.Updates;

namespace RemoteDesktopManager.App;

public partial class App : Application
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;

    public IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        RdpConnectionLauncher.CleanupOrphanedTempFiles(); // D2: 清理上次崩溃遗留的临时 .rdp 文件
        RecordCurrentInstallLocation();
        ApplyTheme(IsSystemDark());
        var services = new ServiceCollection();
        services.AddSingleton<IProfileStore, JsonProfileStore>();
        services.AddSingleton<IRdpFileCodec, RdpFileCodec>();
        services.AddSingleton<IStatusProbe, TcpStatusProbe>();
        services.AddSingleton<ICredentialService, WindowsCredentialService>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IRdpConnectionLauncher, RdpConnectionLauncher>();
        services.AddSingleton<IDataExchangeService, DataExchangeService>();
        var updateHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        services.AddSingleton(updateHttpClient);
        services.AddSingleton<IUpdateService, GitHubUpdateService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        Services = services.BuildServiceProvider();
        Services.GetRequiredService<MainWindow>().Show();
    }

    private static void RecordCurrentInstallLocation()
    {
        try
        {
            var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            if (IsBuildOutputDirectory(baseDirectory)) return;

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\RemoteDesktopManager");
            key?.SetValue("InstallLocation", baseDirectory);
            key?.SetValue("Version", typeof(App).Assembly.GetName().Version?.ToString(3) ?? "未知");
        }
        catch
        {
            // 不让注册表权限问题阻止应用启动；安装器仍会校验标准卸载项。
        }
    }

    private static bool IsBuildOutputDirectory(string path)
    {
        var normalized = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return normalized.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDark { get; private set; }

    public static void ApplyThemePreference(string? preference)
    {
        var dark = preference switch
        {
            "Dark" => true,
            "Light" => false,
            _ => IsSystemDark()
        };
        ApplyTheme(dark);
    }

    public static void ApplyTheme(bool dark)
    {
        IsDark = dark;

        // 深色是设计基线；浅色为等价映射，两套都保持青/紫强调色的识别度。
        SetColor("AppBackgroundBrush", dark ? "#070B12" : "#EDF2F8");
        SetColor("SurfaceBrush", dark ? "#B8151D29" : "#CCFFFFFF");
        SetColor("SurfaceAltBrush", dark ? "#8C1E2836" : "#9EFFFFFF");
        SetColor("SurfaceSolidBrush", dark ? "#141B26" : "#FFFFFF");
        SetColor("SurfaceHoverBrush", dark ? "#B32A3648" : "#B3DCE8F5");
        SetColor("BorderBrush", dark ? "#14FFFFFF" : "#1A102034");
        SetColor("BorderStrongBrush", dark ? "#24FFFFFF" : "#2E102034");
        SetColor("TextPrimaryBrush", dark ? "#E7EEF7" : "#0E1B2B");
        SetColor("TextSecondaryBrush", dark ? "#94A6BB" : "#4C627A");
        SetColor("TextTertiaryBrush", dark ? "#5F7185" : "#7A8CA1");
        SetColor("AccentBrush", dark ? "#3BE3F2" : "#07788A");
        SetColor("AccentHoverBrush", dark ? "#6BEDF8" : "#059AB0");
        SetColor("AccentSubtleBrush", dark ? "#1A3BE3F2" : "#1707788A");
        SetColor("VioletBrush", dark ? "#A98BFF" : "#6540D6");
        SetColor("VioletSubtleBrush", dark ? "#1FA98BFF" : "#176540D6");
        SetColor("SuccessBrush", dark ? "#3ADE86" : "#12794A");
        SetColor("SuccessSubtleBrush", dark ? "#1F3ADE86" : "#1712794A");
        SetColor("WarningBrush", dark ? "#FFC65C" : "#8A5A00");
        SetColor("WarningSubtleBrush", dark ? "#1FFFC65C" : "#178A5A00");
        SetColor("DangerBrush", dark ? "#FF7285" : "#BE2F46");
        SetColor("DangerSubtleBrush", dark ? "#1FFF7285" : "#17BE2F46");
        SetColor("OnAccentBrush", dark ? "#04222A" : "#FFFFFF");
        // 勾选框填充在两套主题下都是亮青，对勾统一用深色才够对比度
        SetColor("OnCheckedBrush", "#04222A");

        // 主按钮渐变：浅色下换成深青→深紫，配白字才够对比度
        SetGradient("AccentGradientBrush",
            dark ? "#3BE3F2" : "#0A7C90",
            dark ? "#A98BFF" : "#5B39C4");

        // 勾选框填充：两套主题都用偏亮的青，配白色对勾；深色下略提亮
        SetGradient("CheckedFillBrush",
            dark ? "#3BE3F2" : "#22C9DB",
            dark ? "#1FB6CE" : "#12A8C4");

        if (Current is not null)
        {
            // 浅色下背景光晕过强会显脏，降低不透明度而不是换颜色。
            Current.Resources["GlowOpacity"] = dark ? 1.0 : 0.42;
            foreach (Window window in Current.Windows)
            {
                ApplyWindowTheme(window);
            }
        }

        // 首次之后再启用过渡动画，避免启动时出现一次无意义的颜色渐变。
        _themeApplied = true;
    }

    private static bool _themeApplied;

    private static readonly Duration ThemeFade = new(TimeSpan.FromMilliseconds(320));

    private static void SetGradient(string key, string startColor, string endColor)
    {
        if (Current?.Resources[key] is not LinearGradientBrush brush || brush.IsFrozen) return;
        if (brush.GradientStops.Count < 2) return;
        AnimateStop(brush.GradientStops[0], startColor);
        AnimateStop(brush.GradientStops[^1], endColor);
    }

    private static void AnimateStop(GradientStop stop, string color)
    {
        var parsed = (Color)ColorConverter.ConvertFromString(color);
        if (stop.Color == parsed) return;
        if (!_themeApplied)
        {
            stop.Color = parsed;
            return;
        }
        stop.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(parsed, ThemeFade) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void SetColor(string key, string color)
    {
        if (Current is null) return;
        var parsedColor = (Color)ColorConverter.ConvertFromString(color);
        if (Current.Resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            if (brush.Color == parsedColor) return;
            // 首次应用直接赋值，避免启动时出现一次无意义的过渡。
            if (!_themeApplied)
            {
                brush.Color = parsedColor;
                return;
            }
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(parsedColor, ThemeFade) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        else
        {
            Current.Resources[key] = new SolidColorBrush(parsedColor);
        }
    }

    private void ApplicationWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window) ApplyWindowTheme(window);
    }

    public static void ApplyWindowTheme(Window window)
    {
        if (Current is null) return;

        window.Background = Current.FindResource("AppBackgroundBrush") as Brush ?? Brushes.Transparent;
        window.Foreground = Current.FindResource("TextPrimaryBrush") as Brush ?? Brushes.White;

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var enabled = IsDark ? 1 : 0;
        if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref enabled, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch { return false; }
    }
}
