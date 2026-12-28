using System.ComponentModel;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>A game in a grid: its box art, or its console on its colour, with the name under it.</summary>
public sealed class GameCard : ContentView
{
    private readonly Grid _art = new();
    private readonly Label _title = new() { FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _system = new() { FontSize = 11, TextColor = Theme.Muted, MaxLines = 1 };
    private GameItem? _game;

    public GameCard(Func<GameItem, Task> open)
    {
        _art.HeightRequest = Widgets.CoverHeight;
        Content = new VerticalStackLayout { Padding = 6, Spacing = 4, Children = { Widgets.Rounded(_art), _title, _system } };
        Anim.OnTap(this, () => _game is null ? Task.CompletedTask : open(_game));
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_game is not null) _game.PropertyChanged -= OnChanged;
        _game = BindingContext as GameItem;
        if (_game is null) return;
        _game.PropertyChanged += OnChanged; // box art arrives later
        _title.Text = _game.Title;
        _system.Text = _game.IsMissing ? $"{_game.System} · File not found" : _game.System;
        Widgets.Art(_art, _game, 64);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameItem.CoverPath)) MainThread.BeginInvokeOnMainThread(() => Widgets.Art(_art, _game!, 64));
    }
}
