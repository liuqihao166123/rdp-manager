using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using RemoteDesktopManager.App.ViewModels;

namespace RemoteDesktopManager.App;

public partial class ProfileEditorWindow : Window
{
    public ProfileEditorViewModel ViewModel { get; }

    public ProfileEditorWindow(ProfileEditorViewModel viewModel)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        ViewModel = viewModel;
        DataContext = viewModel;
    }

    // 从 SecurePassword 直接取出 char[]，避免经由 PasswordBox.Password 生成无法清零的 string 明文副本。
    private void PasswordInput_OnPasswordChanged(object sender, RoutedEventArgs e)
        => ViewModel.SetPassword(ExtractChars(PasswordInput.SecurePassword));

    private static char[] ExtractChars(SecureString secure)
    {
        if (secure.Length == 0) return Array.Empty<char>();
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(secure);
        try
        {
            var chars = new char[secure.Length];
            Marshal.Copy(pointer, chars, 0, chars.Length);
            return chars;
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
        }
    }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var errors = ViewModel.PrepareForSave();
        if (errors.Count > 0)
        {
            ThemedMessageBox.Show(this, string.Join(Environment.NewLine, errors), "请检查输入",
                image: MessageBoxImage.Warning, primaryText: "返回修改", primaryGlyph: "\uE70F");
            return;
        }
        DialogResult = true;
    }
}
