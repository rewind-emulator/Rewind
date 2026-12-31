using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>
/// A list of categories, each opening its own page. They are the same settings file the desktop app uses.
/// </summary>
public sealed class SettingsPage : ContentPage
{
    private readonly VerticalStackLayout _groups = new() { Padding = 14, Spacing = 8 };

    private readonly string? _section;

    /// <param name="section">The one category to show; null for the list of them.</param>
    public SettingsPage(MainViewModel main, GameCatalog catalog, string? section = null)
    {
        _section = section;
        Title = L.T(section ?? "Settings");
        var s = main.Settings;
        BindingContext = s;

        var rescan = new Button { Text = L.T("Scan games again"), BackgroundColor = Theme.Accent, TextColor = Colors.White, CornerRadius = 12, Command = catalog.ScanCommand };
        var add = new Button { Text = L.T("Add folder…"), BackgroundColor = Theme.Accent, TextColor = Colors.White, CornerRadius = 12, Command = catalog.AddFolderCommand };
        var folders = new VerticalStackLayout { Spacing = 4 };
        void ListFolders()
        {
            folders.Clear();
            foreach (var folder in catalog.Folders)
            {
                var remove = new Button { Text = L.T("Remove"), BackgroundColor = Theme.Button, TextColor = Theme.Text, CornerRadius = 12, Command = catalog.RemoveFolderCommand, CommandParameter = folder };
                folders.Add(Row(System.IO.Path.GetFileName(folder.TrimEnd('/')), folder, remove));
            }
            if (catalog.Folders.Count == 0) folders.Add(Row("Games folder", "None chosen yet", null));
        }
        ListFolders();
        if (section == "Library") catalog.Changed += () => MainThread.BeginInvokeOnMainThread(ListFolders);


        var themes = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var palette in Theme.All)
        {
            var chip = new Button
            {
                Text = palette == Theme.Current ? "✓ " + palette.Name : palette.Name, CornerRadius = 14, Margin = 4,
                BackgroundColor = Color.FromArgb(palette.Surface), TextColor = Color.FromArgb(palette.Text),
                BorderWidth = 2, BorderColor = Color.FromArgb(palette.Accent),
            };
            chip.Clicked += (_, _) => main.Settings.ThemeName = palette.Name;
            themes.Add(chip);
        }
        Group("Theme", themes);

        var languages = L.Languages.Select(language =>
        {
            var button = Theme.MakeButton((language.Code == L.Code ? "✓ " : "") + language.Name);
            button.Clicked += (_, _) => main.Settings.Language = language.Code;
            return (View)button;
        }).ToArray();
        Group("Language", languages);

        var clean = new Button { BackgroundColor = Theme.Button, TextColor = Theme.Text, CornerRadius = 12 };
        void CountMissing()
        {
            var count = catalog.MissingCount;
            clean.Text = count == 0 ? L.T("No missing games") : L.F("Remove missing games ({0})", count);
            clean.IsEnabled = count > 0;
        }
        CountMissing();
        if (section == "Library") catalog.Changed += () => MainThread.BeginInvokeOnMainThread(CountMissing);
        clean.Clicked += async (_, _) =>
        {
            if (await DisplayAlertAsync(L.T("Remove missing games"),
                    L.F("{0} games have no file any more. Take them off the list? Their saves are kept.", catalog.MissingCount), L.T("Remove"), L.T("Cancel")))
                catalog.RemoveMissing();
            CountMissing();
        };

        var restore = new Button { BackgroundColor = Theme.Button, TextColor = Theme.Text, CornerRadius = 12 };
        void CountRemoved()
        {
            restore.Text = L.F("Restore removed games ({0})", catalog.RemovedCount);
            restore.IsVisible = catalog.RemovedCount > 0;
        }
        CountRemoved();
        if (section == "Library") catalog.Changed += () => MainThread.BeginInvokeOnMainThread(CountRemoved);
        restore.Clicked += (_, _) => catalog.RestoreRemoved();

        Group("Library",
            Row("Download box art", "Asking the picture databases tells them which games you have", Toggle(nameof(AppSettings.DownloadArt))),
            folders, add, rescan, clean, restore);
        if (section == "Library") Group("Library", new StorageChoices(catalog));

        var volume = new Slider { Minimum = 0, Maximum = 100, WidthRequest = 150, MinimumTrackColor = Theme.Accent, ThumbColor = Theme.Accent };
        volume.SetBinding(Slider.ValueProperty, nameof(AppSettings.Volume), BindingMode.TwoWay);
        var video = new VideoSettingsViewModel(s);
        Group("Video",
            Row("Scaling", null, Choice(video.ScalingModes, nameof(AppSettings.Scaling))),
            Row("Filter", null, Choice(video.Filters, nameof(AppSettings.Filter))));

        Group("Audio",
            Row("Mute", null, Toggle(nameof(AppSettings.Muted))),
            Row("Volume", null, volume));

        Group("Playing",
            Row("Save where you left off", "A save state on leaving a game, taken up again the next time", Toggle(nameof(AppSettings.SaveOnExit))),
            Row("Rewind", "Hold ⏪, or turn a finger on the picture: left goes back. Up to PS1 and N64", Toggle(nameof(AppSettings.Rewind))));

        Group("Touch controls",
            Row("Size", null, Range(nameof(AppSettings.TouchScale), 0.7, 1.3)),
            Row("Opacity", null, Range(nameof(AppSettings.TouchOpacity), 0.2, 1)),
            Row("Vibrate on press", null, Toggle(nameof(AppSettings.TouchHaptics))));

        if (section == "Cloud sync") Group("Cloud sync", new CloudSyncPanel(main.CloudSync));

        Group("About", Row("Rewind", L.F("Version {0}", AppInfo.VersionString), null),
            Row("Touch buttons", "From libretro's common-overlays, licensed CC BY 4.0 (github.com/libretro/common-overlays)", null));
        if (section is null) Categories(main, catalog);
        Content = new ScrollView { Content = _groups };
    }

    private void Categories(MainViewModel main, GameCatalog catalog)
    {
        void Category(string name, string value, Func<Page> page)
        {
            var row = Row(name, null, new Label { Text = value.Length == 0 ? "›" : value + "  ›", TextColor = Theme.Muted, VerticalOptions = LayoutOptions.Center });
            row.Padding = new Thickness(16, 14);
            Anim.OnTap(row, () => Navigation.PushAsync(page()));
            _groups.Add(Widgets.Rounded(row, 14, Theme.Raised));
        }
        SettingsPage Section(string name) => new(main, catalog, name);
        var folders = catalog.Folders.Count;
        Category("Language", L.Languages.First(l => l.Code == L.Code).Name, () => Section("Language"));
        Category("Theme", Theme.Current.Name, () => Section("Theme"));
        Category("Library", folders == 1 ? L.T("1 folder") : L.F("{0} folders", folders), () => Section("Library"));
        Category("Cloud sync", main.CloudSync.IsOn ? main.CloudSync.ProviderName : "", () => Section("Cloud sync"));
        Category("Video", "", () => Section("Video"));
        Category("Audio", "", () => Section("Audio"));
        Category("Playing", "", () => Section("Playing"));
        Category("Touch controls", "", () => Section("Touch controls"));
        Category("Console settings", "", () => new ConsolesPage(main));
        Category("About", "", () => Section("About"));
    }

    private static Switch Toggle(string property)
    {
        var toggle = new Switch();
        toggle.SetBinding(Switch.IsToggledProperty, property, BindingMode.TwoWay);
        return toggle;
    }

    private static Slider Range(string property, double min, double max)
    {
        var slider = new Slider { Maximum = max, Minimum = min, WidthRequest = 150, MinimumTrackColor = Theme.Accent, ThumbColor = Theme.Accent };
        slider.SetBinding(Slider.ValueProperty, property, BindingMode.TwoWay);
        return slider;
    }

    private static Picker Choice(string[] options, string property)
    {
        var picker = new Picker { ItemsSource = options, TextColor = Theme.Text, WidthRequest = 160 };
        picker.SetBinding(Picker.SelectedItemProperty, property, BindingMode.TwoWay);
        return picker;
    }

    private static Grid Row(string title, string? detail, View? control)
    {
        var text = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { new Label { Text = L.T(title) } } };
        if (detail is not null) text.Add(new Label { Text = L.T(detail), FontSize = 12, TextColor = Theme.Muted });
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 12, Padding = new Thickness(0, 6) };
        row.Add(text, 0, 0);
        if (control is not null) row.Add(control, 1, 0);
        return row;
    }

    private void Group(string title, params View[] rows)
    {
        if (_section != title) return;
        var stack = new VerticalStackLayout { Spacing = 4 };
        foreach (var row in rows) stack.Add(row);
        _groups.Add(new Border { BackgroundColor = Theme.Raised, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = 16, Content = stack });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        for (var i = 0; i < _groups.Count; i++) Anim.Enter((VisualElement)_groups[i], i * 50);
    }
}
