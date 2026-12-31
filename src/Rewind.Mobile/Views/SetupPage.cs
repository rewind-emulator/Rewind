using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>The first run: the language, and the folder the games are in.</summary>
public sealed class SetupPage : ContentPage
{
    public SetupPage(MainViewModel main)
    {
        BackgroundColor = Theme.Surface;
        FlowDirection = L.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        Label Words(string text, double size, Color color) => new()
        {
            Text = text, FontSize = size, TextColor = color, HorizontalTextAlignment = TextAlignment.Center,
        };

        var languages = new FlexLayout
        {
            Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Center,
        };
        foreach (var (code, name) in L.Languages)
        {
            var button = Theme.MakeButton(name, primary: code == L.Code);
            button.Margin = 4;
            button.Clicked += (_, _) => main.Settings.Language = code;
            languages.Add(button);
        }

        var chosen = Words("", 12, Theme.Muted);
        var add = Theme.MakeButton("Choose games folder", primary: true);
        var done = Theme.MakeButton("Continue", primary: true);
        var skip = Theme.MakeButton("Skip for now");
        void Show()
        {
            var any = main.Catalog.Folders.Count > 0;
            chosen.Text = string.Join("\n", main.Catalog.Folders);
            chosen.IsVisible = done.IsVisible = any;
            skip.IsVisible = !any;
        }
        Show();
        add.Clicked += async (_, _) =>
        {
            await main.Catalog.AddFolderCommand.ExecuteAsync(null);
            Show();
        };
        done.Clicked += (_, _) => main.Settings.SetupDone = true;
        skip.Clicked += (_, _) => main.Settings.SetupDone = true;

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(26, 56), Spacing = 16,
                Children =
                {
                    Words(L.T("Welcome to Rewind"), 26, Theme.Text),
                    Words(L.T("Choose your language and your folders. Everything can be changed later in Settings."), 14, Theme.Muted),
                    languages, chosen, add, new StorageChoices(main.Catalog), done, skip,
                },
            },
        };
    }
}
