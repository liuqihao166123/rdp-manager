using System.Windows;
using RemoteDesktopManager.App.ViewModels;

namespace RemoteDesktopManager.App;

public partial class ImportConflictWindow : Window
{
    // E3: 动作常量代理到 ViewModel，保持 MainWindow.xaml.cs 中的引用兼容
    public const string ReplaceAction  = ImportConflictViewModel.ReplaceAction;
    public const string KeepCopyAction = ImportConflictViewModel.KeepCopyAction;
    public const string SkipAction     = ImportConflictViewModel.SkipAction;

    private readonly ImportConflictViewModel _viewModel;

    public ImportConflictWindow(IEnumerable<ImportConflictItem> items)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => App.ApplyWindowTheme(this);
        _viewModel = new ImportConflictViewModel(items);
        ActionColumn.ItemsSource = _viewModel.Actions;
        DataContext = _viewModel;
    }

    private void Import_OnClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
