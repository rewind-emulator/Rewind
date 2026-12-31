using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>The last game, one tap from where it was left; then every game, narrowed by console.</summary>
public sealed class HomePage : ContentPage
{
    private readonly LibraryViewModel _all, _recent;
    private readonly GameSheet _sheet = new();

    protected override bool OnBackButtonPressed()
    {
        if (!_all.Picking) return _sheet.Back() || base.OnBackButtonPressed();
        _all.Picking = false;
        return true;
    }

    private string? _heroShown, _chipsShown;
    private readonly ContentView _hero = new(), _chips = new();
    private readonly CollectionView _list;

    public HomePage(LibraryViewModel all, LibraryViewModel recent)
    {
        (_all, _recent) = (all, recent);
        Title = "Rewind";
        ToolbarItems.Add(new ToolbarItem { Text = L.T("Scan"), Command = all.Catalog.ScanCommand });
        if (all.CloudSync is { IsAvailable: true } cloud) Shell.SetTitleView(this, SyncTitle(cloud));
        var status = new Label { FontSize = 12, TextColor = Theme.Muted, Margin = new Thickness(6, 0) };
        status.SetBinding(Label.TextProperty, new Binding(nameof(GameCatalog.StatusText), source: all.Catalog));
        _list = new CollectionView
        {
            ItemsSource = all.Games,
            Header = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 10, 0, 4), Children = { _hero, _chips, status } },
            EmptyView = new Label
            {
                Text = L.T("No games yet. Choose your games folder in Settings (open the sidebar), then tap Scan."), Padding = 24, FontSize = 13,
                TextColor = Theme.Muted, HorizontalTextAlignment = TextAlignment.Center,
            },
            Margin = new Thickness(8, 0),
        };
        Widgets.Adapt(this, _list, () => new GameCard(Open, Hold));
        SizeChanged += (_, _) => { if (_flat != Widgets.Flat) Reload(); };
        var page = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        page.Add(_list, 0, 0);
        page.Add(PickBar(), 0, 1);
        page.Add(_sheet, 0, 0);
        Grid.SetRowSpan(_sheet, 2);
        Content = page;
        // Coming back from a game does not make the page "appear" again.
        Player.GameLauncher.Closed += Reload;
        all.Catalog.Changed += () => MainThread.BeginInvokeOnMainThread(Reload);
    }

    // The title row with the sync button at its end, beside "Scan". The button turns while there is work.
    private View SyncTitle(CloudSyncViewModel cloud)
    {
        var icon = new Microsoft.Maui.Controls.Shapes.Path
        {
            Data = (Microsoft.Maui.Controls.Shapes.Geometry)new Microsoft.Maui.Controls.Shapes.PathGeometryConverter().ConvertFromInvariantString(
                "M12,4 V1 L8,5 L12,9 V6 A6,6 0 0 1 18,12 C18,13 17.75,13.97 17.3,14.8 L18.76,16.26 C19.54,15.03 20,13.57 20,12 A8,8 0 0 0 12,4 Z M12,18 A6,6 0 0 1 6,12 C6,11 6.25,10.03 6.7,9.2 L5.24,7.74 C4.46,8.97 4,10.43 4,12 A8,8 0 0 0 12,20 V23 L16,19 L12,15 Z")!,
            Fill = Theme.Text, WidthRequest = 24, HeightRequest = 24, Aspect = Stretch.None, // drawn in its own 24 x 24, so it turns about its middle
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, InputTransparent = true,
        };
        var button = new Grid { WidthRequest = 48, HeightRequest = 48, BackgroundColor = Colors.Transparent, Children = { icon } };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (cloud.IsBusy) return;
            await cloud.QuickSyncCommand.ExecuteAsync(null);
            var words = cloud.HasConflicts ? cloud.ConflictText : cloud.StatusText;
            Android.Widget.Toast.MakeText(Android.App.Application.Context, words, Android.Widget.ToastLength.Long)!.Show();
        };
        button.GestureRecognizers.Add(tap);

        void Turn()
        {
            if (!cloud.IsBusy) { icon.AbortAnimation("spin"); icon.Rotation = 0; }
            else if (!icon.AnimationIsRunning("spin"))
                new Animation(angle => icon.Rotation = angle, 0, 360).Commit(icon, "spin", length: 900, repeat: () => true);
        }
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CloudSyncViewModel.IsBusy)) MainThread.BeginInvokeOnMainThread(Turn);
        }
        button.Loaded += (_, _) => { cloud.PropertyChanged += Changed; Turn(); };
        button.Unloaded += (_, _) => cloud.PropertyChanged -= Changed;

        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(new Label { Text = "Rewind", FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Theme.Text, VerticalOptions = LayoutOptions.Center }, 0, 0);
        row.Add(button, 1, 0);
        return row;
    }

    private Task Open(GameItem game)
    {
        if (!_all.Picking) return _sheet.OpenAsync(game, Reload);
        _all.TapCommand.Execute(game);
        return Task.CompletedTask;
    }

    // A finger held on a game starts choosing, with that game.
    private void Hold(GameItem game)
    {
        if (_sheet.IsVisible) return;
        if (!_all.Picking) _all.Picking = true;
        if (!game.IsPicked) _ = Open(game);
    }

    // Shown while several games are being chosen.
    private View PickBar()
    {
        var remove = Theme.MakeButton("Remove", primary: true);
        var cancel = Theme.MakeButton("Cancel");
        cancel.Command = _all.TogglePickingCommand;
        remove.Clicked += async (_, _) =>
        {
            var count = _all.PickedCount;
            if (count > 0 && await DisplayAlertAsync(L.T("Remove from the list"), L.F("Remove {0} games? Their files and saves are kept.", count), L.T("Remove"), L.T("Cancel")))
                _all.RemovePicked();
        };
        var bar = new Grid
        {
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8, Padding = new Thickness(14, 8),
            BackgroundColor = Theme.Bar, IsVisible = false,
        };
        bar.Add(cancel, 0, 0);
        bar.Add(remove, 1, 0);
        void Update()
        {
            bar.IsVisible = _all.Picking;
            remove.Text = _all.RemoveText;
        }
        _all.PropertyChanged += (_, _) => Update();
        Update();
        return bar;
    }

    private bool _flat;

    private void Reload()
    {
        _flat = Widgets.Flat;
        _all.Refresh();
        _recent.Refresh();
        // What has not changed is left alone, so the list stays where it was scrolled to.
        var chips = string.Join('|', _all.Systems) + ">" + _all.SelectedSystem;
        if (chips != _chipsShown)
        {
            _chipsShown = chips;
            _chips.Content = Widgets.Chips(_all.Systems, _all.SelectedSystem, system =>
            {
                _all.SelectedSystem = system;
                Reload();
            });
        }
        var last = _recent.Games.FirstOrDefault();
        var hero = last is null ? "" : $"{last.Id}|{last.Title}|{last.CoverPath}|{last.LastPlayedText}|{Widgets.CanResume(last)}|{_flat}";
        if (hero == _heroShown) return;
        _heroShown = hero;
        _hero.Content = last is null ? null : Hero(last);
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
            Text = L.T(Widgets.CanResume(game) ? "▶  Resume" : "▶  Play"), BackgroundColor = Theme.Accent, TextColor = Colors.White,
            CornerRadius = 18, HeightRequest = 38, Padding = new Thickness(18, 0), HorizontalOptions = LayoutOptions.Start,
        };
        resume.Clicked += async (_, _) =>
        {
            await Anim.Press(resume);
            if (Player.GameLauncher.Play(game, Widgets.CanResume(game)) is { } problem) await DisplayAlertAsync(game.Title, problem, L.T("OK"));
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
