namespace RemoteDesktopManager.Core.Models;

public sealed class RdpOptions
{
    public bool FullScreen { get; set; } = true;
    public int? DesktopWidth { get; set; }
    public int? DesktopHeight { get; set; }
    public bool DynamicResolution { get; set; } = true;
    public bool UseMultimon { get; set; }
    public string SelectedMonitors { get; set; } = string.Empty;
    public bool SmartSizing { get; set; }

    public bool RedirectClipboard { get; set; } = true;
    public string DrivesToRedirect { get; set; } = string.Empty;
    public bool RedirectPrinters { get; set; }
    public bool RedirectSmartCards { get; set; } = true;
    public int AudioMode { get; set; }
    public bool CaptureAudio { get; set; }
    public string CamerasToRedirect { get; set; } = string.Empty;
    public string UsbDevicesToRedirect { get; set; } = string.Empty;
    public string DevicesToRedirect { get; set; } = string.Empty;
    public bool RedirectComPorts { get; set; }
    public bool RedirectWebAuthn { get; set; } = true;
    public int KeyboardHook { get; set; } = 2;

    public bool AutoReconnect { get; set; } = true;
    public bool BandwidthAutoDetect { get; set; } = true;
    public bool NetworkAutoDetect { get; set; } = true;
    public bool Compression { get; set; } = true;
    public bool VideoPlaybackMode { get; set; } = true;
    public bool DisableWallpaper { get; set; }
    public bool AllowFontSmoothing { get; set; } = true;
    public bool AllowDesktopComposition { get; set; } = true;
    public bool DisableMenuAnimations { get; set; }
    public bool DisableThemes { get; set; }
    public bool DisableFullWindowDrag { get; set; }

    public bool AdminSession { get; set; }
    public bool EnableCredSsp { get; set; } = true;
    public int AuthenticationLevel { get; set; } = 2;
    public bool EnableEntraAuthentication { get; set; }
    public string GatewayHost { get; set; } = string.Empty;
    public int GatewayUsageMethod { get; set; }
    public bool PromptCredentialOnce { get; set; } = true;
    public string AlternateShell { get; set; } = string.Empty;

    public RdpOptions Clone() => (RdpOptions)MemberwiseClone();
}
