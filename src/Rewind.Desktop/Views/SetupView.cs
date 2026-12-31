using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

/// <summary>The first run: the language, and the folder the games are in.</summary>
public sealed class SetupView : UserControl
{
    public SetupView(MainViewModel main)
    {
        var page = new StackPanel { Spacing = 14, Width = 560, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Center };
        TextBlock Words(string text, string? style = null)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            if (style is not null) block.Classes.Add(style);
            page.Children.Add(block);
            return block;
        }

        Words(L.T("Welcome to Rewind"), "h1");
        Words(L.T("Choose your language and your folders. Everything can be changed later in Settings."), "muted");

        var languages = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (code, name) in L.Languages)
        {
            var button = new Button { Content = name, Margin = new Thickness(4) };
            button.Classes.Add(code == L.Code ? "accent" : "ghost");
            button.Click += (_, _) => main.Settings.Language = code;
            languages.Children.Add(button);
        }
        page.Children.Add(languages);

        var chosen = Words("", "muted");
        var add = new Button { Content = L.T("Choose games folder"), Padding = new Thickness(22, 12), HorizontalAlignment = HorizontalAlignment.Center };
        var done = new Button { Content = L.T("Continue"), Padding = new Thickness(22, 12), HorizontalAlignment = HorizontalAlignment.Center };
        var skip = new Button { Content = L.T("Skip for now"), HorizontalAlignment = HorizontalAlignment.Center };
        add.Classes.Add("accent");
        done.Classes.Add("accent");
        skip.Classes.Add("ghost");
        void Show()
        {
            var any = main.Catalog.Folders.Count > 0;
            chosen.Text = string.Join("\n", main.Catalog.Folders);
            chosen.IsVisible = done.IsVisible = any;
            skip.IsVisible = !any;
        }
        Show();
        add.Click += async (_, _) =>
        {
            await main.Catalog.AddFolderCommand.ExecuteAsync(null);
            Show();
        };
        done.Click += (_, _) => main.Settings.SetupDone = true;
        skip.Click += (_, _) => main.Settings.SetupDone = true;
        page.Children.Add(add);
        page.Children.Add(new StorageChoices(main.Catalog));
        page.Children.Add(done);
        page.Children.Add(skip);
        Content = new ScrollViewer { Content = page };
    }
}
