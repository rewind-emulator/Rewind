using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>A game in a grid or a row: its box art, or its console on its colour, with the name under it.</summary>
public sealed class GameCard : ContentView
{
    private readonly Grid _art = new() { HeightRequest = 150 };
    private readonly Label _title = new() { FontSize = 13, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _system = new() { FontSize = 11, TextColor = Color.FromArgb("#8A91A5"), MaxLines = 1 };
    private GameItem? _game;

    public GameCard(Func<GameItem, Task> open)
    {
        var frame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Content = _art };
        Content = new VerticalStackLayout { Padding = 6, Spacing = 4, Children = { frame, _title, _system } };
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
        _system.Text = _game.System;
        Draw();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameItem.CoverPath)) MainThread.BeginInvokeOnMainThread(Draw);
    }

    private void Draw()
    {
        if (_game is null) return;
        _art.Children.Clear();
        if (_game.CoverPath is { } cover)
        {
            _art.BackgroundColor = Color.FromArgb("#1E212A");
            _art.Add(new Image { Source = ImageSource.FromFile(cover), Aspect = Aspect.AspectFill });
        }
        else
        {
            _art.BackgroundColor = Color.FromArgb(_game.CoverColor);
            _art.Add(new Image { Source = SystemImages.For(_game.System), WidthRequest = 64, HeightRequest = 64, Opacity = 0.7 });
        }
    }
}
