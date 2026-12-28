using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>The last game, one tap from where it was left; then every game, narrowed by console.</summary>
public sealed class HomePage : ContentPage
{
    private readonly LibraryViewModel _all, _recent;
    private readonly GameSheet _sheet = new();

    protected override bool OnBackButtonPressed() => _sheet.Back() || base.OnBackButtonPressed();
    private readonly ContentView _hero = new(), _chips = new();
    private readonly CollectionView _list;

    public HomePage(LibraryViewModel all, LibraryViewModel recent)
    {
        (_all, _recent) = (all, recent);
        Title = "Rewind";
        ToolbarItems.Add(new ToolbarItem { Text = "Scan", Command = all.Catalog.ScanCommand });
        var status = new Label { FontSize = 12, TextColor = Theme.Muted, Margin = new Thickness(6, 0) };
        status.SetBinding(Label.TextProperty, new Binding(nameof(GameCatalog.StatusText), source: all.Catalog));
        _list = new CollectionView
        {
            ItemsSource = all.Games,
            Header = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 10, 0, 4), Children = { _hero, _chips, status } },
            EmptyView = new Label
            {
                Text = "No games yet. Choose your games folder in Settings (open the sidebar), then tap Scan.", Padding = 24, FontSize = 13,
                TextColor = Theme.Muted, HorizontalTextAlignment = TextAlignment.Center,
            },
            Margin = new Thickness(8, 0),
        };
        Widgets.Adapt(this, _list, () => new GameCard(Open));
        SizeChanged += (_, _) => { if (_flat != Widgets.Flat) Reload(); };
        Content = new Grid { Children = { _list, _sheet } };
        // Coming back from a game does not make the page "appear" again.
        Player.GameLauncher.Closed += Reload;
        all.Catalog.Changed += () => MainThread.BeginInvokeOnMainThread(Reload);
    }

    private Task Open(GameItem game) => _sheet.OpenAsync(game, Reload);

    private bool _flat;

    private void Reload()
    {
        _flat = Widgets.Flat;
        _all.Refresh();
        _recent.Refresh();
        _chips.Content = Widgets.Chips(_all.Systems, _all.SelectedSystem, system =>
        {
            _all.SelectedSystem = system;
            Reload();
        });
        _hero.Content = _recent.Games.FirstOrDefault() is { } last ? Hero(last) : null;
        _hero.IsVisible = _hero.Content is not null;
    }

    private View Hero(GameItem game)
    {
        // Flat, the card is a low strip: a small picture, the name, and the button at the far end.
        var flat = Widgets.Flat;
        var art = new Grid { WidthRequest = flat ? 58 : 96, HeightRequest = flat ? 76 : 125 };
        Widgets.Art(art, game, flat ? 30 : 48);
        var resume = new Button
        {
            Text = Widgets.CanResume(game) ? "▶  Resume" : "▶  Play", BackgroundColor = Theme.Accent, TextColor = Colors.White,
            CornerRadius = 18, HeightRequest = 38, Padding = new Thickness(18, 0), HorizontalOptions = LayoutOptions.Start,
        };
        resume.Clicked += async (_, _) =>
        {
            await Anim.Press(resume);
            if (Player.GameLauncher.Play(game, Widgets.CanResume(game)) is { } problem) await DisplayAlertAsync(game.Title, problem, "OK");
        };
        var words = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, Spacing = 6,
            Children =
            {
                new Label { Text = game.Title, FontSize = 17, FontFamily = Theme.Bold, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation },
                new Label { Text = $"{game.System} · {game.LastPlayedText}", FontSize = 12, TextColor = Theme.Muted },
            },
        };
        if (!flat) words.Add(resume);
        var card = new Grid
        {
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14,
            Padding = flat ? 8 : 12,
            BackgroundColor = Theme.Raised,
        };
        card.Add(Widgets.Rounded(art, 10), 0, 0);
        card.Add(words, 1, 0);
        if (flat)
        {
            resume.VerticalOptions = LayoutOptions.Center;
            card.Add(resume, 2, 0);
        }
        Anim.OnTap(art, () => Open(game));
        // The game's own colours, out of focus, behind the card.
        View face = card;
        if (game.CoverPath is { } cover)
        {
            card.BackgroundColor = Colors.Transparent;
            var behind = Widgets.Backdrop(cover, 0.45);
            behind.InputTransparent = true;
            // The picture takes the card's height, never the other way round.
            behind.HeightRequest = art.HeightRequest + (flat ? 16 : 24);
            face = new Grid { BackgroundColor = Theme.Raised, Children = { behind, card } };
        }
        var frame = Widgets.Rounded(face, 18);
        frame.Margin = 6;
        return frame;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Reload();
        Anim.Enter(_list);
    }
}
