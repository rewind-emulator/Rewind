using Avalonia.Controls;
using Avalonia.Input;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

public partial class BigPictureShell : UserControl
{
    public BigPictureShell()
    {
        InitializeComponent();
        // Shoulder buttons (and Page Up / Page Down) flip between Library, Recent, Favorites and Settings.
        KeyDown += (_, e) =>
        {
            if (DataContext is not MainViewModel vm || vm.IsPlaying) return;
            var step = e.Key == Key.PageUp ? -1 : e.Key == Key.PageDown ? 1 : 0;
            if (step == 0) return;
            var current = vm.NavItems.ToList().FindIndex(n => n.IsActive);
            vm.NavigateCommand.Execute(vm.NavItems[(current + step + vm.NavItems.Count) % vm.NavItems.Count]);
            e.Handled = true;
        };
    }
}
