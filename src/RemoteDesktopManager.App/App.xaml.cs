using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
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
        SetColor("AppBackgroundBrush", dark ? "#14171B" : "#F4F7FB");
        SetColor("SurfaceBrush", dark ? "#1D2126" : "#FFFFFF");
        SetColor("SurfaceAltBrush", dark ? "#242A31" : "#F7F9FC");
        SetColor("SurfaceHoverBrush", dark ? "#2C3540" : "#EEF4FA");
        SetColor("TextPrimaryBrush", dark ? "#F2F5F8" : "#172033");
        SetColor("TextSecondaryBrush", dark ? "#B4BFCC" : "#637083");
        SetColor("TextTertiaryBrush", dark ? "#8290A0" : "#8C98A8");
        SetColor("BorderBrush", dark ? "#343C46" : "#DFE6EF");
        SetColor("AccentBrush", dark ? "#57BDF8" : "#0878D1");
        SetColor("AccentHoverBrush", dark ? "#77CBFA" : "#0568B8");
        SetColor("AccentSubtleBrush", dark ? "#153A50" : "#E6F3FC");
        SetColor("SuccessBrush", dark ? "#73D993" : "#16823B");
        SetColor("SuccessSubtleBrush", dark ? "#183B27" : "#E8F7EE");
        SetColor("WarningBrush", dark ? "#FCE100" : "#9D5D00");
        SetColor("WarningSubtleBrush", dark ? "#443A17" : "#FFF5D7");
        SetColor("DangerBrush", dark ? "#FF9AA6" : "#C42B1C");
        SetColor("DangerSubtleBrush", dark ? "#46262D" : "#FCECEB");

        if (Current is not null)
        {
            foreach (Window window in Current.Windows)
            {
                ApplyWindowTheme(window);
            }
        }
    }

    private static void SetColor(string key, string color)
    {
        if (Current is null) return;
        var parsedColor = (Color)ColorConverter.ConvertFromString(color);
        if (Current.Resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = parsedColor;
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
