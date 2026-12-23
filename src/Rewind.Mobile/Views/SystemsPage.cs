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
        Content = new CollectionView
        {
            ItemsSource = systems.Systems,
            ItemsLayout = new GridItemsLayout(2, ItemsLayoutOrientation.Vertical),
            EmptyView = new Label { Text = "Consoles appear here once there are games.", TextColor = Color.FromArgb("#8A91A5"), Padding = 24 },
            ItemTemplate = new DataTemplate(() => Tile(main)),
            Margin = 8,
        };
    }

    private View Tile(MainViewModel main)
    {
        var picture = new Image { WidthRequest = 72, HeightRequest = 72, HorizontalOptions = LayoutOptions.Center };
        var name = new Label { FontFamily = "OpenSansSemibold", MaxLines = 1 };
        var count = new Label { FontSize = 12, Opacity = 0.8 };
        var tile = new Border
        {
            Margin = 6, Padding = 14, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Content = new VerticalStackLayout { Spacing = 6, Children = { picture, name, count } },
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

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _order = 0;
        _systems.Refresh();
    }
}
