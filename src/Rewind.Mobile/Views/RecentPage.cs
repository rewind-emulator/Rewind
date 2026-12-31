using Rewind.Core.Services;
using Rewind.Core.Models;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>What was played, newest first, under the day it was played.</summary>
public sealed class RecentPage : ContentPage
{
    private readonly LibraryViewModel _games;
    private readonly GameSheet _sheet = new();

    protected override bool OnBackButtonPressed() => _sheet.Back() || base.OnBackButtonPressed();
    private readonly VerticalStackLayout _rows = new() { Padding = new Thickness(16, 8) };

    public RecentPage(LibraryViewModel games)
    {
        _games = games;
        Title = games.Title;
        Content = new Grid { Children = { new ScrollView { Content = _rows }, _sheet } };
        Player.GameLauncher.Closed += Reload;
        games.Catalog.Changed += () => MainThread.BeginInvokeOnMainThread(Reload);
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, Reload);

    private static string When(GameItem game) => (DateTime.Now.Date - game.LastPlayed!.Value.Date).Days switch
    {
        <= 0 => L.T("Today"), 1 => L.T("Yesterday"), < 7 => L.T("This week"), _ => L.T("Earlier"),
    };

    private void Reload()
    {
        _games.Refresh();
        _rows.Clear();
        if (_games.Games.Count == 0) _rows.Add(new Label { Text = L.T(_games.EmptyText), TextColor = Theme.Muted, Padding = 8 });
        foreach (var day in _games.Games.GroupBy(When))
        {
            _rows.Add(new Label { Text = day.Key, FontSize = 12, TextColor = Theme.Muted, Margin = new Thickness(0, 10, 0, 2) });
            foreach (var game in day) _rows.Add(Widgets.GameRow(game, $"{game.System} · {game.PlayTimeText}", Open));
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Reload();
        Anim.Enter(_rows);
    }
}
