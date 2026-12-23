using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile;

public partial class App : Application
{
    public App() => InitializeComponent();

    // Built here, on the UI thread, which the view-models expect.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var main = new MainViewModel(AppSettings.Load(), new AndroidPlatformServices(), folderPicker: new GamesFolder());
        var library = (LibraryViewModel)main.NavItems[0].Page;
        // The first start: the app's own games folder, which needs no permission.
        if (library.Catalog.Folders.Count == 0) library.Catalog.AddFolderCommand.Execute(null);
        return new Window(new AppShell(main));
    }
}
