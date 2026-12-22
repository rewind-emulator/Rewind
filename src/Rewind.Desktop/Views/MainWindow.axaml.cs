using Avalonia.Controls;
using Avalonia.Input;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class MainWindow : Window
{
    private const string BigPicture = "Big Picture";
    private MainViewModel? _vm;
    private string _layoutBeforeBigPicture = "Classic";

    public MainWindow() => InitializeComponent();

    public void Show(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        if (vm.Settings.LayoutName != BigPicture) _layoutBeforeBigPicture = vm.Settings.LayoutName;
        ApplyLayout(vm.Settings.LayoutName);
        vm.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppSettings.LayoutName)) return;
            if (vm.Settings.LayoutName != BigPicture) _layoutBeforeBigPicture = vm.Settings.LayoutName;
            ApplyLayout(vm.Settings.LayoutName);
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // F11 goes in and out of Big Picture.
        if (e.Key != Key.F11 || _vm is null) return;
        _vm.Settings.LayoutName = _vm.Settings.LayoutName == BigPicture ? _layoutBeforeBigPicture : BigPicture;
        e.Handled = true;
    }

    /// <summary>A layout theme is just a different shell over the same view-models.</summary>
    private void ApplyLayout(string name)
    {
        Host.Content = name switch
        {
            "Top bar" => new TopBarShell(),
            BigPicture => new BigPictureShell(),
            _ => new ClassicShell(),
        };
        // Big Picture is for the sofa: the whole screen, nothing else on it.
        WindowState = name == BigPicture ? WindowState.FullScreen : WindowState.Normal;
    }
}
