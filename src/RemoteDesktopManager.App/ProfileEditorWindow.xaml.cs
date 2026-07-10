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

    private void PasswordInput_OnPasswordChanged(object sender, RoutedEventArgs e) => ViewModel.Password = PasswordInput.Password;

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
