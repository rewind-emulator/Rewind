using System.Collections.ObjectModel;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>Finding a game by name, or by who made its console.</summary>
public sealed class SearchPage : ContentPage
{
    private readonly GameCatalog _catalog;
    private readonly GameSheet _sheet = new();

    protected override bool OnBackButtonPressed() => _sheet.Back() || base.OnBackButtonPressed();
    private readonly ObservableCollection<GameItem> _found = new();
    private readonly ContentView _chips = new();
    private string _text = "", _maker = "All";

    private static readonly string[] Makers = { "All", "Sony", "Nintendo", "Sega", "Atari" };

    private static string MakerOf(string system) => system switch
    {
        _ when system.StartsWith("PlayStation") || system == "PSP" => "Sony",
        "NES" or "Famicom Disk System" or "SNES" or "Game Boy" or "Game Boy Color" or "Game Boy Advance" or "Nintendo DS"
            or "Virtual Boy" or "Nintendo 64" or "GameCube" or "Wii" or "Nintendo 3DS" => "Nintendo",
        "Master System" or "Game Gear" or "SG-1000" or "Genesis" or "Sega CD" or "Saturn" or "Dreamcast" => "Sega",
        _ when system.StartsWith("Atari") => "Atari",
        _ => "",
    };

    public SearchPage(GameCatalog catalog)
    {
        _catalog = catalog;
        Title = L.T("Search");
        var search = new SearchBar { Placeholder = L.T("Search games"), FontSize = 13, HeightRequest = 42, MinimumHeightRequest = 42, TextColor = Theme.Text, PlaceholderColor = Theme.Muted, BackgroundColor = Theme.Raised };
        search.TextChanged += (_, e) => { _text = e.NewTextValue ?? ""; Find(); };
        var list = new CollectionView
        {
            ItemsSource = _found,
            ItemTemplate = new DataTemplate(() =>
            {
                var row = new ContentView();
                row.BindingContextChanged += (_, _) =>
                {
                    if (row.BindingContext is GameItem game) row.Content = Widgets.GameRow(game, game.System, Open);
                };
                return row;
            }),
            EmptyView = new Label { Text = L.T("Nothing found."), TextColor = Theme.Muted, HorizontalOptions = LayoutOptions.Center, Padding = 24 },
        };
        var page = new Grid
        {
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star) },
            RowSpacing = 10, Padding = new Thickness(14, 10, 14, 0),
        };
        page.Add(Widgets.Rounded(search, 14, Theme.Raised), 0, 0);
        page.Add(_chips, 0, 1);
        page.Add(list, 0, 2);
        Content = new Grid { Children = { page, _sheet } };
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, Find);

    private void Find()
    {
        _chips.Content = Widgets.Chips(Makers, _maker, maker => { _maker = maker; Find(); });
        _found.Clear();
        foreach (var game in _catalog.Games
                     .Where(g => _maker == "All" || MakerOf(g.System) == _maker)
                     .Where(g => g.Title.Contains(_text.Trim(), StringComparison.OrdinalIgnoreCase))
                     .OrderBy(g => g.Title))
            _found.Add(game);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Find();
    }
}
