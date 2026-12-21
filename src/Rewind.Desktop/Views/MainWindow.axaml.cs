using Avalonia.Controls;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    public void Show(MainViewModel vm)
    {
        DataContext = vm;
        ApplyLayout(vm.Settings.LayoutName);
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppSettings.LayoutName)) ApplyLayout(vm.Settings.LayoutName);
        };
    }

    /// <summary>A layout theme is just a different shell over the same view-models.</summary>
    private void ApplyLayout(string name)
        => Host.Content = name == "Top bar" ? new TopBarShell() : new ClassicShell();
}
