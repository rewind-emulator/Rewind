using Rewind.Core.ViewModels;
using Rewind.Mobile.Views;

namespace Rewind.Mobile;

/// <summary>Four tabs at the bottom; settings behind the button at the top, as phone emulators usually have it.</summary>
public sealed class AppShell : Shell
{
    public AppShell(MainViewModel main)
    {
        var surface = Color.FromArgb("#14161C");
        SetBackgroundColor(this, surface);
        SetForegroundColor(this, Colors.White);
        SetTitleColor(this, Colors.White);
        SetTabBarBackgroundColor(this, Color.FromArgb("#1A1D25"));
        SetTabBarForegroundColor(this, Color.FromArgb("#5B8CFF"));
        SetTabBarTitleColor(this, Color.FromArgb("#5B8CFF"));
        SetTabBarUnselectedColor(this, Color.FromArgb("#8A91A5"));
        FlyoutBehavior = FlyoutBehavior.Disabled;

        LibraryViewModel Page(int i) => (LibraryViewModel)main.NavItems[i].Page;
        var library = Page(0);
        var recent = Page(2);
        var favorites = Page(3);
        // Its own list, so typing here does not filter the home page.
        var search = new LibraryViewModel(library.Catalog, main, LibraryFilter.All, "Search", "Nothing found.", _ => true);

        var tabs = new TabBar();
        void Add(string title, string icon, Func<ContentPage> page)
        {
            var content = new ShellContent { Title = title, Icon = icon + ".png", ContentTemplate = new DataTemplate(() =>
            {
                var made = page();
                made.ToolbarItems.Add(new ToolbarItem("Settings", "icon_settings.png",
                    async () => await Navigation.PushAsync(new SettingsPage(main, library.Catalog))));
                return made;
            }) };
            tabs.Items.Add(content);
        }
        Add("Home", "tab_home", () => new HomePage(library, recent, favorites));
        Add("Favorites", "tab_favorites", () => new GridPage(favorites));
        Add("Systems", "tab_systems", () => new SystemsPage(main, (SystemsViewModel)main.NavItems[1].Page));
        Add("Search", "tab_search", () => new GridPage(search, withSearch: true));
        Items.Add(tabs);
    }
}
