using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>What slides up from the bottom when a game is tapped.</summary>
public sealed class GameSheet : Grid
{
    private readonly BoxView _shade = new() { Color = Colors.Black, Opacity = 0 };
    private readonly Border _panel;
    private readonly Label _title = new() { FontSize = 20, FontFamily = "OpenSansSemibold" };
    private readonly Label _info = new() { TextColor = Color.FromArgb("#8A91A5") };
    private readonly Button _favorite = new() { BackgroundColor = Color.FromArgb("#5B8CFF"), TextColor = Colors.White, CornerRadius = 12 };
    private GameItem? _game;
    private Action? _closed;

    public GameSheet()
    {
        IsVisible = false;
        _panel = new Border
        {
            BackgroundColor = Color.FromArgb("#1E212A"), StrokeThickness = 0, VerticalOptions = LayoutOptions.End,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(24, 24, 0, 0) },
            Padding = new Thickness(24, 20, 24, 28),
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    _title, _info,
                    new Label { Text = "Playing on the phone is not ready yet.", FontSize = 12, TextColor = Color.FromArgb("#8A91A5") },
                    _favorite,
                },
            },
        };
        Add(_shade);
        Add(_panel);
        var close = new TapGestureRecognizer();
        close.Tapped += async (_, _) => await CloseAsync();
        _shade.GestureRecognizers.Add(close);
        _favorite.Clicked += async (_, _) =>
        {
            if (_game is null) return;
            _game.IsFavorite = !_game.IsFavorite;
            Show();
            await Anim.Press(_favorite);
        };
    }

    private void Show()
    {
        _title.Text = _game!.Title;
        _info.Text = $"{_game.System} · {_game.LastPlayedText}";
        _favorite.Text = _game.IsFavorite ? "★ In favorites" : "☆ Add to favorites";
    }

    public async Task OpenAsync(GameItem game, Action closed)
    {
        _game = game;
        _closed = closed;
        Show();
        IsVisible = true;
        _panel.TranslationY = 320;
        await Task.WhenAll(_shade.FadeToAsync(0.55, 220), _panel.TranslateToAsync(0, 0, 300, Easing.CubicOut));
    }

    public async Task CloseAsync()
    {
        await Task.WhenAll(_shade.FadeToAsync(0, 180), _panel.TranslateToAsync(0, 320, 220, Easing.CubicIn));
        IsVisible = false;
        _closed?.Invoke();
    }
}
