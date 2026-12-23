using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>A grid of games: favorites, one console's games, or search results.</summary>
public sealed class GridPage : ContentPage
{
    private readonly LibraryViewModel _games;
    private readonly GameSheet _sheet = new();
    private readonly CollectionView _list;

    public GridPage(LibraryViewModel games, bool withSearch = false)
    {
        _games = games;
        Title = games.Title;
        var empty = new Label { Text = games.EmptyText, TextColor = Color.FromArgb("#8A91A5"), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        _list = new CollectionView
        {
            ItemsSource = games.Games,
            ItemsLayout = new GridItemsLayout(3, ItemsLayoutOrientation.Vertical),
            ItemTemplate = new DataTemplate(() => new GameCard(Open)),
            EmptyView = empty,
            Margin = new Thickness(8, 4),
        };
        var page = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        if (withSearch)
        {
            var search = new SearchBar { Placeholder = "Search games", TextColor = Colors.White, PlaceholderColor = Color.FromArgb("#8A91A5"), BackgroundColor = Color.FromArgb("#1E212A"), Margin = 12 };
            search.TextChanged += (_, e) => games.SearchText = e.NewTextValue ?? "";
            page.Add(search, 0, 0);
        }
        page.Add(_list, 0, 1);
        page.Add(_sheet, 0, 0);
        Grid.SetRowSpan(_sheet, 2);
        Content = page;
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, _games.Refresh);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _games.Refresh();
        Anim.Enter(_list);
    }
}
