using System.Windows;

namespace RemoteDesktopManager.App;

public partial class TextPromptWindow : Window
{
    public string Value => ValueInput.Text.Trim();
    public TextPromptWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        Loaded += (_, _) => ValueInput.Focus();
    }
    private void Create_OnClick(object sender, RoutedEventArgs e)
    {
        if (Value.Length == 0) { ThemedMessageBox.Show(this, "请输入分组名称。", "提示", primaryText: "知道了"); return; }
        DialogResult = true;
    }
}
