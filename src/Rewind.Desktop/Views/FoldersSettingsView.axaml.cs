using Rewind.Core.ViewModels;
using Avalonia.Controls;

namespace Rewind.Desktop.Views;

public partial class FoldersSettingsView : UserControl
{
    public FoldersSettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Storage.Content = DataContext is FoldersSettingsViewModel vm ? new StorageChoices(vm.Catalog) : null;
    }
}
