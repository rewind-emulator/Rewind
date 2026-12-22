using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;
using Rewind.Desktop.Audio;
using Rewind.Desktop.Platform;
using Rewind.Desktop.Views;

namespace Rewind.Desktop;

public partial class App : Application
{
    private ResourceInclude? _currentTheme;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = AppSettings.Load();
            ApplyTheme(settings.ThemeName);
            settings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AppSettings.ThemeName)) ApplyTheme(settings.ThemeName);
            };

            var platform = new DesktopServices(() => desktop.Shutdown());
            var window = new MainWindow();
            var picker = new FolderPicker(window);
            if (platform.Gamepads is { } padList) PadStyle.Current.Attach(padList);
            var main = new MainViewModel(settings, platform, (rate, latency) => new OpenAlOutput(rate, latency), picker, picker);
            window.Show(main);
            PadMenuDriver? padDriver = platform.Gamepads is { } pads ? new PadMenuDriver(pads, window, main) : null;
            desktop.Exit += (_, _) =>
            {
                padDriver?.Dispose();
                main.Shutdown();
                platform.Gamepads?.Dispose();
            };
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Swaps the colour/shape/font token dictionary; every DynamicResource updates live.</summary>
    private void ApplyTheme(string name)
    {
        var file = name.Replace(" ", "");
        var include = new ResourceInclude(new Uri("avares://Rewind.Desktop/"))
        {
            Source = new Uri($"avares://Rewind.Desktop/Themes/{file}.axaml"),
        };

        if (_currentTheme is not null) Resources.MergedDictionaries.Remove(_currentTheme);
        Resources.MergedDictionaries.Add(include);
        _currentTheme = include;

        RequestedThemeVariant = name is "Daylight" or "Game Boy" ? ThemeVariant.Light : ThemeVariant.Dark;
    }
}
