using Rewind.Core.Services;
using Rewind.Core.Library;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>The consoles by maker; choosing one opens its emulator's settings.</summary>
public sealed class ConsolesPage : ContentPage
{
    private readonly MainViewModel _main;
    private readonly VerticalStackLayout _rows = new() { Padding = 14, Spacing = 2 };

    public ConsolesPage(MainViewModel main)
    {
        _main = main;
        Title = L.T("Consoles");
        Content = new ScrollView { Content = _rows };
    }

    // Built again on return, so that what was just changed is counted.
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _rows.Clear();
        foreach (var maker in ConsoleList.Playable(_main.Updates.Components.Select(i => i.Component)).GroupBy(c => c.Maker))
        {
            _rows.Add(new Label { Text = maker.Key, Style = (Style)Application.Current!.Resources["Section"] });
            foreach (var console in maker) _rows.Add(Row(console));
        }
    }

    private View Row(ConsoleEntry console)
    {
        var mark = new BoxView { Color = Color.FromArgb(console.Color), WidthRequest = 5, CornerRadius = 3 };
        var text = new VerticalStackLayout
        {
            Children =
            {
                new Label { Text = console.System, FontSize = 15 },
                new Label { Text = console.Detail, FontSize = 12, TextColor = Theme.Muted },
            },
        };
        var row = new Grid
        {
            Padding = new Thickness(8, 9), ColumnSpacing = 14,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) },
        };
        row.Add(mark, 0, 0);
        row.Add(text, 1, 0);
        Anim.OnTap(row, () => Navigation.PushAsync(new OptionsPage(console.Core, console.System)));
        return row;
    }
}
