using Rewind.Core.Services;
using System.ComponentModel;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>A game in a grid: its box art, or its console on its colour, with the name under it.</summary>
public sealed class GameCard : ContentView
{
    // Made once and only given other pictures while the list scrolls: building views then is what stutters.
    private readonly Image _behind = new() { Aspect = Aspect.AspectFill, Opacity = 0.35 };
    private readonly Image _cover = new() { Aspect = Aspect.AspectFit };
    private readonly Image _icon = new() { WidthRequest = 64, HeightRequest = 64, Opacity = 0.7 };
    private readonly Label _picked = new()
    {
        Text = "✓", FontSize = 44, TextColor = Colors.White, BackgroundColor = Color.FromArgb("#99000000"), IsVisible = false,
        HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center,
    };
    private readonly Grid _art = new();
    private readonly Label _title = new() { FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _system = new() { FontSize = 11, TextColor = Theme.Muted, MaxLines = 1 };
    private GameItem? _game;

    public GameCard(Func<GameItem, Task> open, Action<GameItem>? held = null)
    {
        _art.HeightRequest = Widgets.CoverHeight;
        _art.Children.Add(_behind);
        _art.Children.Add(_cover);
        _art.Children.Add(_icon);
        var frame = new Grid { Children = { Widgets.Rounded(_art), Widgets.Rounded(_picked) } };
        Content = new VerticalStackLayout { Padding = 6, Spacing = 4, Children = { frame, _title, _system } };
        if (held is null) Anim.OnTap(this, () => _game is null ? Task.CompletedTask : open(_game));
        else HandlerChanged += (_, _) =>
        {
            // Both are the system's own here: it tells a tap, a held finger and a scroll apart, and buzzes on the hold.
            if (Handler?.PlatformView is not Android.Views.View view) return;
            view.Clickable = view.LongClickable = true;
            view.SetOnClickListener(new Touch(async () =>
            {
                if (_game is not { } game) return;
                Anim.Tick();
                await Anim.Press(this);
                await open(game);
            }));
            view.SetOnLongClickListener(new Touch(() => { if (_game is { } game) held(game); }));
        };
    }

    private sealed class Touch(Action act) : Java.Lang.Object, Android.Views.View.IOnClickListener, Android.Views.View.IOnLongClickListener
    {
        public void OnClick(Android.Views.View? view) => act();
        public bool OnLongClick(Android.Views.View? view) { act(); return true; }
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_game is not null) _game.PropertyChanged -= OnChanged;
        _game = BindingContext as GameItem;
        if (_game is null) return;
        _game.PropertyChanged += OnChanged; // box art arrives later
        _title.Text = _game.Title;
        _system.Text = _game.IsMissing ? $"{_game.System} · {L.T("File not found")}" : _game.System;
        _picked.IsVisible = _game.IsPicked;
        // A game whose file is gone is drawn grey.
        _art.Opacity = _title.Opacity = _game.IsMissing ? 0.35 : 1;
        ShowArt();
    }

    private void ShowArt()
    {
        var cover = _game!.CoverPath;
        _art.BackgroundColor = cover is null ? Color.FromArgb(_game.CoverColor) : Theme.Raised;
        _cover.IsVisible = _behind.IsVisible = cover is not null;
        _icon.IsVisible = cover is null;
        _cover.Source = cover is null ? null : ImageSource.FromFile(cover);
        _behind.Source = cover is null ? null : Widgets.Soft(cover);
        if (cover is null) _icon.Source = SystemImages.For(_game.System);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => MainThread.BeginInvokeOnMainThread(() =>
    {
        if (_game is null) return;
        if (e.PropertyName == nameof(GameItem.CoverPath)) ShowArt();
        if (e.PropertyName == nameof(GameItem.IsPicked)) _picked.IsVisible = _game.IsPicked;
        if (e.PropertyName == nameof(GameItem.Title)) _title.Text = _game.Title;
    });
}
