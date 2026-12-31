using Rewind.Core.Services;
using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>What slides up from the bottom when a game is tapped.</summary>
public sealed class GameSheet : Grid
{
    private readonly BoxView _shade = new() { Color = Colors.Black, Opacity = 0 };
    private readonly Border _panel;
    private readonly Grid _starts = new()
    {
        ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, RowDefinitions = { new(GridLength.Auto), new(GridLength.Auto) },
        ColumnSpacing = 8, RowSpacing = 10,
    };
    private readonly Label _title = new() { FontSize = 20, FontFamily = Theme.Bold };
    private readonly Label _info = new() { TextColor = Theme.Muted };
    private readonly Button _play = new() { BackgroundColor = Theme.Accent, TextColor = Colors.White, CornerRadius = 12 };
    private readonly Button _restart = Theme.MakeButton("Start from the beginning");
    private readonly Grid _art = new() { WidthRequest = 64, HeightRequest = 84 };
    private readonly Button _favorite = Theme.MakeButton("");
    private readonly Button _details = Theme.MakeButton("Details");
    private readonly Button _remove = Theme.MakeButton("Remove from the list (file and saves are kept)");
    private readonly Label _message = new() { FontSize = 12, TextColor = Color.FromArgb("#FFB454") };
    private readonly Button _syncButton = Theme.MakeButton("Sync this game");
    private readonly ActivityIndicator _spinner = new() { Color = Theme.Accent, HeightRequest = 24 };
    private readonly Label _syncStatus = new() { FontSize = 12, TextColor = Theme.Muted };
    private readonly Button _keepDevice = Theme.MakeButton("Keep this device");
    private readonly Button _keepCloud = Theme.MakeButton("Keep cloud");
    private Rewind.Core.ViewModels.GameSync? _sync;
    private GameItem? _game;
    private Action? _closed;
    private bool _changed; // only then is the page behind filled again

    public GameSheet()
    {
        IsVisible = false;
        _panel = new Border
        {
            BackgroundColor = Theme.Raised, StrokeThickness = 0, VerticalOptions = LayoutOptions.End,
            MaximumWidthRequest = 520, // not a band across a flat screen
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(24, 24, 0, 0) },
            Padding = new Thickness(24, 20, 24, 28),
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    Header(), _message, _starts, SyncRows(), _remove, Actions(),
                },
            },
        };
        _starts.Add(_play);
        _starts.Add(_restart);
        SizeChanged += (_, _) => { if (_game is not null) Arrange(); };
        Add(_shade);
        Add(_panel);
        var close = new TapGestureRecognizer();
        close.Tapped += async (_, _) => await CloseAsync();
        _shade.GestureRecognizers.Add(close);
        // Pulled down, the sheet goes away; let go early, it springs back.
        var pull = new PanGestureRecognizer();
        var pulled = 0.0;
        pull.PanUpdated += async (_, e) =>
        {
            switch (e.StatusType)
            {
                case GestureStatus.Running:
                    pulled = Math.Max(0, _panel.TranslationY + e.TotalY);
                    _panel.TranslationY = pulled;
                    break;
                case GestureStatus.Completed or GestureStatus.Canceled:
                    if (pulled > 90) await CloseAsync();
                    else await _panel.TranslateToAsync(0, 0, 160, Easing.CubicOut);
                    pulled = 0;
                    break;
            }
        };
        _panel.GestureRecognizers.Add(pull);
        _syncButton.Clicked += (_, _) => _sync?.SyncCommand.Execute(null);
        _keepDevice.Clicked += (_, _) => _sync?.KeepDeviceCommand.Execute(null);
        _keepCloud.Clicked += (_, _) => _sync?.KeepCloudCommand.Execute(null);
        _play.Clicked += async (_, _) => await PlayAsync(_play, _game is not null && Widgets.CanResume(_game));
        _restart.Clicked += async (_, _) => await PlayAsync(_restart, false);
        _details.Clicked += async (_, _) =>
        {
            if (_game is not { } game) return;
            await CloseAsync();
            await Shell.Current.Navigation.PushAsync(new GameDetailsPage(game));
        };
        _remove.Clicked += async (_, _) =>
        {
            if (_game is null) return;
            _changed = true;
            var game = _game;
            await CloseAsync();
            Player.GameLauncher.Main?.Catalog.Remove(new[] { game });
        };
        _favorite.Clicked += async (_, _) =>
        {
            if (_game is null) return;
            _game.IsFavorite = !_game.IsFavorite;
            _changed = true;
            Show();
            await Anim.Press(_favorite);
        };
    }

    private void Tell(string problem)
    {
        _message.Text = problem;
        _message.IsVisible = true;
    }

    private async Task PlayAsync(Button pressed, bool resume)
    {
        if (_game is null) return;
        Anim.Tick();
        await Anim.Press(pressed);
        var problem = Player.GameLauncher.Play(_game, resume);
        if (problem is null) await CloseAsync();
        else Tell(problem);
    }

    private View Header()
    {
        var words = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 2, Children = { _title, _info } };
        var header = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 14 };
        header.Add(Widgets.Rounded(_art, 10), 0, 0);
        header.Add(words, 1, 0);
        return header;
    }

    private View SyncRows() => new VerticalStackLayout { Spacing = 8, Children = { _syncButton, _spinner, _syncStatus, _keepDevice, _keepCloud } };

    private void ShowSync()
    {
        var on = _sync is { IsAvailable: true } && !_game!.IsMissing;
        _syncButton.IsVisible = on;
        _syncButton.Text = _sync?.ButtonText ?? "";
        var busy = _sync?.IsBusy == true;
        _syncButton.IsEnabled = _play.IsEnabled = _restart.IsEnabled = !busy;
        _spinner.IsVisible = _spinner.IsRunning = on && busy;
        var conflict = _sync?.Conflict;
        _syncStatus.Text = conflict is null ? _sync?.Status
            : $"{_sync!.Status}\n{L.T("This device")}: {conflict.LocalInfo}\n{L.T("Cloud")}: {conflict.CloudInfo}\n{L.T("The one you do not keep is backed up.")}";
        _syncStatus.IsVisible = on && !string.IsNullOrEmpty(_syncStatus.Text);
        _keepDevice.IsVisible = _keepCloud.IsVisible = on && conflict is not null;
    }

    private View Actions()
    {
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) }, ColumnSpacing = 8 };
        row.Add(_favorite, 0, 0);
        row.Add(_details, 1, 0);
        return row;
    }

    // Flat, there is little height: the two ways to start sit side by side and everything draws closer.
    private void Arrange()
    {
        var flat = Widgets.Flat;
        var both = _restart.IsVisible;
        Grid.SetRow(_play, 0);
        Grid.SetColumn(_play, 0);
        Grid.SetColumnSpan(_play, flat && both ? 1 : 2);
        Grid.SetRow(_restart, flat ? 0 : 1);
        Grid.SetColumn(_restart, flat ? 1 : 0);
        Grid.SetColumnSpan(_restart, flat ? 1 : 2);
        _art.WidthRequest = flat ? 42 : 64;
        _art.HeightRequest = flat ? 55 : 84;
        _panel.Padding = flat ? new Thickness(20, 12) : new Thickness(24, 20, 24, 28);
        ((VerticalStackLayout)_panel.Content!).Spacing = flat ? 8 : 10;
    }

    private void Show()
    {
        _title.Text = _game!.Title;
        _info.Text = _game.IsMissing ? $"{_game.System} · {L.T("File not found")}" : $"{_game.System} · {_game.LastPlayedText}";
        _starts.IsVisible = !_game.IsMissing;
        _favorite.Text = L.T(_game.IsFavorite ? "★ Favorite" : "☆ Favorite");
        var resume = Widgets.CanResume(_game);
        _play.Text = L.T(resume ? "▶  Resume where you left" : "▶  Play");
        _restart.IsVisible = resume;
        Widgets.Art(_art, _game, 36);
        _message.IsVisible = !string.IsNullOrEmpty(_message.Text);
        ShowSync();
        Arrange();
    }

    public async Task OpenAsync(GameItem game, Action closed)
    {
        _game = game;
        _closed = closed;
        _changed = false;
        _message.Text = "";
        _sync = Player.GameLauncher.Main?.SyncFor(game);
        if (_sync is { } sync) sync.PropertyChanged += (_, _) => { if (_sync == sync) Show(); };
        Show();
        IsVisible = true;
        _panel.TranslationY = 420;
        BlurPage(18);
        await Task.WhenAll(_shade.FadeToAsync(Blur.Supported ? 0.3 : 0.55, 220), _panel.TranslateToAsync(0, 0, 300, Easing.CubicOut));
    }

    // Everything on the page except the sheet itself.
    private void BlurPage(float radius)
    {
        if (Parent is not Layout page) return;
        foreach (var child in page.Children.OfType<VisualElement>())
            if (child != this) Blur.Set(child.Handler?.PlatformView as Android.Views.View, radius);
    }

    /// <summary>The phone's back button: closes the sheet if it is up.</summary>
    public bool Back()
    {
        if (!IsVisible) return false;
        _ = CloseAsync();
        return true;
    }

    public async Task CloseAsync()
    {
        BlurPage(0);
        await Task.WhenAll(_shade.FadeToAsync(0, 180), _panel.TranslateToAsync(0, 420, 220, Easing.CubicIn));
        IsVisible = false;
        if (_changed) _closed?.Invoke();
    }
}
