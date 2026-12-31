using Rewind.Core.Services;
using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.ViewModels;
using Rewind.Mobile.Views;

namespace Rewind.Mobile;

/// <summary>Tabs at the bottom, and a sidebar (the button at the top, or a swipe) with Settings and its shortcuts.</summary>
public sealed class AppShell : Shell
{
    public AppShell(MainViewModel main, bool openSettings = false)
    {
        var surface = Theme.Surface;
        SetBackgroundColor(this, surface);
        SetForegroundColor(this, Theme.Text);
        SetTitleColor(this, Theme.Text);
        SetTabBarBackgroundColor(this, Theme.Bar);
        SetTabBarForegroundColor(this, Theme.Accent);
        SetTabBarTitleColor(this, Theme.Accent);
        SetTabBarUnselectedColor(this, Theme.Muted);
        FlyoutBehavior = FlyoutBehavior.Flyout;
        FlowDirection = L.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        FlyoutBackgroundColor = Theme.Bar;
        FlyoutWidth = 280;
        FlyoutHeader = new Label
        {
            Text = "Rewind", FontSize = 24, FontFamily = Theme.Bold, TextColor = Theme.Text,
            Padding = new Thickness(22, 46, 22, 18),
        };
        ItemTemplate = new DataTemplate(SidebarRow);

        LibraryViewModel Page(int i) => (LibraryViewModel)main.NavItems[i].Page;
        var library = Page(0);
        var recent = Page(2);
        var favorites = Page(3);
        // The places to play from are tabs at the bottom; the sidebar holds them as one entry, and Settings.
        var games = new FlyoutItem { Title = L.T("Games"), FlyoutIcon = "tab_home.png" };
        void Add(string title, string icon, Func<ContentPage> page) => games.Items.Add(new Tab
        {
            Title = L.T(title), Icon = icon + ".png",
            Items = { new ShellContent { ContentTemplate = new DataTemplate(page) } },
        });
        Add("Home", "tab_home", () => new HomePage(library, recent));
        Add("Systems", "tab_systems", () => new SystemsPage(main, (SystemsViewModel)main.NavItems[1].Page));
        Add("Recent", "tab_recent", () => new RecentPage(recent));
        Add("Favorites", "tab_favorites", () => new GridPage(favorites));
        Add("Search", "tab_search", () => new SearchPage(library.Catalog));
        Items.Add(games);
        void Sidebar(string title, string icon, Func<ContentPage> page) => Items.Add(new FlyoutItem
        {
            Title = L.T(title), FlyoutIcon = icon + ".png",
            Items = { new ShellContent { Title = L.T(title), ContentTemplate = new DataTemplate(page) } },
        });
        Sidebar("Settings", "icon_settings", () => new SettingsPage(main, library.Catalog));
        Sidebar("Game folders", "icon_folder", () => new SettingsPage(main, library.Catalog, "Library"));
        Sidebar("Consoles", "icon_consoles", () => new ConsolesPage(main));
        Sidebar("About", "icon_about", () => new SettingsPage(main, library.Catalog, "About"));
        if (openSettings) CurrentItem = Items[1];
    }

    // The page behind the sidebar goes out of focus as the sidebar comes over it.
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler?.PlatformView is AndroidX.DrawerLayout.Widget.DrawerLayout drawer)
            drawer.AddDrawerListener(new SoftenBehind(drawer));
        else Android.Util.Log.Warn("RewindUi", $"No drawer to blur behind: {Handler?.PlatformView?.GetType().Name ?? "none"}");
    }

    private sealed class SoftenBehind(AndroidX.DrawerLayout.Widget.DrawerLayout layout)
        : AndroidX.DrawerLayout.Widget.DrawerLayout.SimpleDrawerListener
    {
        public override void OnDrawerSlide(Android.Views.View drawerView, float slideOffset)
        {
            for (var i = 0; i < layout.ChildCount; i++)
                if (layout.GetChildAt(i) is { } child && !child.Equals(drawerView)) Blur.Set(child, slideOffset * 18);
        }
    }

    // Back goes one step: out of the sidebar, a pushed page or a sheet; then from any other page to Home.
    protected override bool OnBackButtonPressed()
    {
        if (FlyoutIsPresented) { FlyoutIsPresented = false; return true; }
        if (base.OnBackButtonPressed()) return true;
        var games = Items[0];
        if (CurrentItem == games && games.CurrentItem == games.Items[0]) return false; // Home: leave the app
        CurrentItem = games;
        games.CurrentItem = games.Items[0];
        return true;
    }

    private static object SidebarRow()
    {
        var icon = new Image { WidthRequest = 22, HeightRequest = 22 };
        icon.SetBinding(Image.SourceProperty, "FlyoutIcon");
        var title = new Label { TextColor = Theme.Text, FontSize = 15, VerticalOptions = LayoutOptions.Center };
        title.SetBinding(Label.TextProperty, "Title");
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }, ColumnSpacing = 16, Padding = new Thickness(16, 13) };
        row.Add(icon, 0, 0);
        row.Add(title, 1, 0);
        var back = new Border { Margin = new Thickness(10, 2), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, Content = row };

        static VisualState State(string name, Color color) => new()
        {
            Name = name, Setters = { new Setter { Property = VisualElement.BackgroundColorProperty, Value = color } },
        };
        VisualStateManager.SetVisualStateGroups(back, new VisualStateGroupList
        {
            new VisualStateGroup { Name = "CommonStates", States = { State("Normal", Colors.Transparent), State("Selected", Theme.Selected) } },
        });
        return back;
    }
}
