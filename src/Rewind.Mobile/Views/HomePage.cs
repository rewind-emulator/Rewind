using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>What was played lately and the favorites as rows, then every game.</summary>
public sealed class HomePage : ContentPage
{
    private readonly LibraryViewModel _all, _recent, _favorites;
    private readonly GameSheet _sheet = new();
    private readonly View _recentRow, _favoriteRow;
    private readonly CollectionView _list;

    public HomePage(LibraryViewModel all, LibraryViewModel recent, LibraryViewModel favorites)
    {
        (_all, _recent, _favorites) = (all, recent, favorites);
        Title = "Rewind";
        _recentRow = Row("Continue playing", recent);
        _favoriteRow = Row("Favorites", favorites);
        _list = new CollectionView
        {
            ItemsSource = all.Games,
            ItemsLayout = new GridItemsLayout(3, ItemsLayoutOrientation.Vertical),
            ItemTemplate = new DataTemplate(() => new GameCard(Open)),
            Header = new VerticalStackLayout { Children = { _recentRow, _favoriteRow, new Label { Text = "All games", Style = Section } } },
            EmptyView = new Label
            {
                Text = $"No games yet. Add some in Settings, or copy them to:\n{GamesFolder.Path}", Padding = 24, FontSize = 13,
                TextColor = Color.FromArgb("#8A91A5"), HorizontalTextAlignment = TextAlignment.Center,
            },
            Margin = new Thickness(8, 0),
        };
        Content = new Grid { Children = { _list, _sheet } };
        // Coming back from a game does not make the page "appear" again.
        Player.GameLauncher.Closed += Reload;
    }

    private static Style Section => (Style)Application.Current!.Resources["Section"];

    private View Row(string title, LibraryViewModel games)
    {
        var strip = new HorizontalStackLayout();
        BindableLayout.SetItemTemplate(strip, new DataTemplate(() => new GameCard(Open) { WidthRequest = 124 }));
        BindableLayout.SetItemsSource(strip, games.Games);
        return new VerticalStackLayout
        {
            Children = { new Label { Text = title, Style = Section }, new ScrollView { Orientation = ScrollOrientation.Horizontal, Content = strip } },
        };
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, Reload);

    private void Reload()
    {
        _all.Refresh();
        _recent.Refresh();
        _favorites.Refresh();
        _recentRow.IsVisible = _recent.Games.Count > 0;
        _favoriteRow.IsVisible = _favorites.Games.Count > 0;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Reload();
        Anim.Enter(_list);
    }
}
