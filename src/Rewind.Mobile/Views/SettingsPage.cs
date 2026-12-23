using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>Settings in groups. They are the same settings file the desktop app uses.</summary>
public sealed class SettingsPage : ContentPage
{
    private readonly VerticalStackLayout _groups = new() { Padding = 14, Spacing = 8 };

    public SettingsPage(MainViewModel main, GameCatalog catalog)
    {
        Title = "Settings";
        var s = main.Settings;
        BindingContext = s;

        var rescan = new Button { Text = "Scan games again", BackgroundColor = Color.FromArgb("#5B8CFF"), TextColor = Colors.White, CornerRadius = 12, Command = catalog.ScanCommand };
        var add = new Button { Text = "Add games…", BackgroundColor = Color.FromArgb("#5B8CFF"), TextColor = Colors.White, CornerRadius = 12 };
        add.Clicked += async (_, _) =>
        {
            add.IsEnabled = false;
            try
            {
                var count = await GamesFolder.ImportAsync();
                await catalog.ScanCommand.ExecuteAsync(null);
                add.Text = count > 0 ? $"Added {count}. Add more…" : "Add games…";
            }
            catch (Exception e) { add.Text = $"Could not add: {e.Message}"; }
            finally { add.IsEnabled = true; }
        };

        Group("Library",
            Row("Download box art", "Asking the picture databases tells them which games you have", Toggle(nameof(AppSettings.DownloadArt))),
            Row("Games folder", GamesFolder.Path, null),
            add, rescan);

        var volume = new Slider { Minimum = 0, Maximum = 100, WidthRequest = 150, MinimumTrackColor = Color.FromArgb("#5B8CFF"), ThumbColor = Color.FromArgb("#5B8CFF") };
        volume.SetBinding(Slider.ValueProperty, nameof(AppSettings.Volume), BindingMode.TwoWay);
        var video = new VideoSettingsViewModel(s);
        Group("Video and sound",
            Row("Scaling", null, Choice(video.ScalingModes, nameof(AppSettings.Scaling))),
            Row("Filter", null, Choice(video.Filters, nameof(AppSettings.Filter))),
            Row("Mute", null, Toggle(nameof(AppSettings.Muted))),
            Row("Volume", null, volume));

        Group("On-screen controller",
            Row("Size", null, Range(nameof(AppSettings.TouchScale), 0.7, 1.3)),
            Row("Opacity", null, Range(nameof(AppSettings.TouchOpacity), 0.2, 1)),
            Row("Vibrate on press", null, Toggle(nameof(AppSettings.TouchHaptics))));

        Group("About", Row("Rewind", $"Version {AppInfo.VersionString}", null));
        Content = new ScrollView { Content = _groups };
    }

    private static Switch Toggle(string property)
    {
        var toggle = new Switch();
        toggle.SetBinding(Switch.IsToggledProperty, property, BindingMode.TwoWay);
        return toggle;
    }

    private static Slider Range(string property, double min, double max)
    {
        var slider = new Slider { Maximum = max, Minimum = min, WidthRequest = 150, MinimumTrackColor = Color.FromArgb("#5B8CFF"), ThumbColor = Color.FromArgb("#5B8CFF") };
        slider.SetBinding(Slider.ValueProperty, property, BindingMode.TwoWay);
        return slider;
    }

    private static Picker Choice(string[] options, string property)
    {
        var picker = new Picker { ItemsSource = options, TextColor = Colors.White, WidthRequest = 160 };
        picker.SetBinding(Picker.SelectedItemProperty, property, BindingMode.TwoWay);
        return picker;
    }

    private static View Row(string title, string? detail, View? control)
    {
        var text = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { new Label { Text = title } } };
        if (detail is not null) text.Add(new Label { Text = detail, FontSize = 12, TextColor = Color.FromArgb("#8A91A5") });
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 12, Padding = new Thickness(0, 6) };
        row.Add(text, 0, 0);
        if (control is not null) row.Add(control, 1, 0);
        return row;
    }

    private void Group(string title, params View[] rows)
    {
        var stack = new VerticalStackLayout { Spacing = 4 };
        foreach (var row in rows) stack.Add(row);
        _groups.Add(new Label { Text = title, Style = (Style)Application.Current!.Resources["Section"] });
        _groups.Add(new Border { BackgroundColor = Color.FromArgb("#1E212A"), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, Padding = 16, Content = stack });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        for (var i = 0; i < _groups.Count; i++) Anim.Enter((VisualElement)_groups[i], i * 50);
    }
}
