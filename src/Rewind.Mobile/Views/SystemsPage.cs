using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>The consoles that have games, as coloured tiles.</summary>
public sealed class SystemsPage : ContentPage
{
    private readonly SystemsViewModel _systems;
    private int _order;

    public SystemsPage(MainViewModel main, SystemsViewModel systems)
    {
        _systems = systems;
        Title = "Systems";
        var list = new CollectionView
        {
            ItemsSource = systems.Systems,
            EmptyView = new Label { Text = "Consoles appear here once there are games.", TextColor = Theme.Muted, Padding = 24 },
            Margin = 8,
        };
        Widgets.Adapt(this, list, () => Tile(main), flatWidth: 190);
        Content = list;
    }

    private View Tile(MainViewModel main)
    {
        var picture = new Image { WidthRequest = 56, HeightRequest = 56, HorizontalOptions = LayoutOptions.Start };
        var name = new Label { TextColor = Colors.White, FontFamily = Theme.Bold, MaxLines = 1 };
        var count = new Label { TextColor = Colors.White, FontSize = 12, Opacity = 0.8 };
        var tile = new Border
        {
            Margin = 6, Padding = 14, HeightRequest = Widgets.Flat ? 118 : 150, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 },
            // The picture at the top, the name and the count at the bottom.
            Content = Stack(picture, new VerticalStackLayout { VerticalOptions = LayoutOptions.End, Children = { name, count } }),
        };
        tile.BindingContextChanged += (_, _) =>
        {
            if (tile.BindingContext is not SystemTile system) return;
            tile.BackgroundColor = Color.FromArgb(system.Color);
            picture.Source = SystemImages.For(system.Name);
            name.Text = system.Name;
            count.Text = system.CountText;
            Anim.Enter(tile, Math.Min(_order++, 8) * 45);
        };
        Anim.OnTap(tile, async () =>
        {
            if (tile.BindingContext is not SystemTile system) return;
            _systems.OpenCommand.Execute(system);
            if (main.CurrentPage is LibraryViewModel { IsSystemPage: true } games) await Navigation.PushAsync(new GridPage(games));
        });
        return tile;
    }

    private static Grid Stack(View top, View bottom)
    {
        var grid = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        grid.Add(top, 0, 0);
        grid.Add(bottom, 0, 1);
        return grid;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _order = 0;
        _systems.Refresh();
    }
}
