using Rewind.Core.Services;
using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>Big covers, two across: favorites, or one console's games.</summary>
public sealed class GridPage : ContentPage
{
    private readonly LibraryViewModel _games;
    private readonly GameSheet _sheet = new();

    protected override bool OnBackButtonPressed() => _sheet.Back() || base.OnBackButtonPressed();
    private readonly CollectionView _list;

    public GridPage(LibraryViewModel games)
    {
        _games = games;
        Title = games.Title;
        _list = new CollectionView
        {
            ItemsSource = games.Games,
            EmptyView = new Label { Text = L.T(games.EmptyText), TextColor = Theme.Muted, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
            Margin = new Thickness(8, 4),
        };
        Widgets.Adapt(this, _list, () => new GameCard(Open));
        Content = new Grid { Children = { _list, _sheet } };
        Player.GameLauncher.Closed += games.Refresh;
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, _games.Refresh);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _games.Refresh();
        Anim.Enter(_list);
    }
}
