using System.Globalization;
using System.Windows;
using RemoteDesktopManager.Core.Models;

namespace RemoteDesktopManager.App;

public enum UpdateWindowAction
{
    Later,
    OpenReleasePage,
    IgnoreVersion
}

public partial class UpdateWindow : Window
{
    private const string MissingReleaseNotes = "此版本没有提供发布说明。";

    public UpdateWindow(UpdateInfo updateInfo, string currentVersionText)
    {
        ArgumentNullException.ThrowIfNull(updateInfo);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersionText);

        UpdateInfo = updateInfo;
        CurrentVersionText = currentVersionText;
        LatestVersionText = updateInfo.VersionText;
        ReleaseTitle = updateInfo.Title;
        ReleaseNotesText = string.IsNullOrWhiteSpace(updateInfo.ReleaseNotes)
            ? MissingReleaseNotes
            : updateInfo.ReleaseNotes;
        PublishedAtDisplay = updateInfo.PublishedAt?.ToLocalTime().ToString("D", CultureInfo.CurrentCulture) ?? "未知";

        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        DataContext = this;
    }

    public UpdateInfo UpdateInfo { get; }
    public string CurrentVersionText { get; }
    public string LatestVersionText { get; }
    public string ReleaseTitle { get; }
    public string ReleaseNotesText { get; }
    public string PublishedAtDisplay { get; }
    public UpdateWindowAction Action { get; private set; } = UpdateWindowAction.Later;

    private void Later_OnClick(object sender, RoutedEventArgs e)
    {
        Action = UpdateWindowAction.Later;
        DialogResult = true;
    }

    private void OpenReleasePage_OnClick(object sender, RoutedEventArgs e)
    {
        Action = UpdateWindowAction.OpenReleasePage;
        DialogResult = true;
    }

    private void IgnoreVersion_OnClick(object sender, RoutedEventArgs e)
    {
        Action = UpdateWindowAction.IgnoreVersion;
        DialogResult = true;
    }
}
