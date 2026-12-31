using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile;

public partial class App : Application
{
    public App() => InitializeComponent();

    // Built here, on the UI thread, which the view-models expect.
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var platform = new AndroidPlatformServices();
        var main = new MainViewModel(AppSettings.Load(), platform,
            createAudio: (rate, latency) => new Player.AndroidAudioOutput(rate, latency),
            folderPicker: new GamesFolder(), imagePicker: new PicturePicker());
        Player.GameLauncher.Use(main, platform.Pads);
        var library = (LibraryViewModel)main.NavItems[0].Page;
        // Earlier versions added a folder of their own inside Android/data. Drop it unless games are in it.
        var old = GamesFolder.OldDefault;
        if (library.Catalog.Folders.Contains(old) && !Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories).Any())
            library.Catalog.RemoveFolderCommand.Execute(old);
        Theme.Use(this, main.Settings);
        var window = new Window(main.Settings.SetupDone ? new AppShell(main) : new Views.SetupPage(main));
        main.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(AppSettings.ThemeName) or nameof(AppSettings.Language) or nameof(AppSettings.SetupDone))) return;
            // The pages take their colours when they are made: make them again, back on Settings.
            Theme.Use(this, main.Settings);
            window.Page = main.Settings.SetupDone
                ? new AppShell(main, openSettings: e.PropertyName != nameof(AppSettings.SetupDone))
                : new Views.SetupPage(main);
            (Platform.CurrentActivity as MainActivity)?.FitBars();
        };
        return window;
    }
}
