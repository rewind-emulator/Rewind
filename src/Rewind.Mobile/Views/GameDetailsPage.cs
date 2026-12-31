using Rewind.Core.Services;
using Rewind.Core.Emulation;
using Rewind.Core.Models;

namespace Rewind.Mobile.Views;

/// <summary>A game's own page: its name, its picture and everything set for this game alone.</summary>
public sealed class GameDetailsPage : ContentPage
{
    private readonly GameItem _game;
    private readonly Grid _art = new() { WidthRequest = 150, HeightRequest = 200, HorizontalOptions = LayoutOptions.Center };

    public GameDetailsPage(GameItem game)
    {
        _game = game;
        Title = game.Title;
        var main = Player.GameLauncher.Main!;
        var scope = OptionStore.GameScope(game.Id);
        var rows = new VerticalStackLayout { Padding = 18, Spacing = 10 };
        rows.Add(Widgets.Rounded(_art, 12));
        rows.Add(new Label { Text = $"{game.System} · {game.PlayTimeText} · {game.LastPlayedText}", TextColor = Theme.Muted, HorizontalTextAlignment = TextAlignment.Center });

        Heading("Name");
        var name = new Entry { Text = game.Title, Placeholder = L.T("Empty: the file's own name") };
        var save = Theme.MakeButton("Save name");
        save.Clicked += (_, _) =>
        {
            main.Catalog.Rename(game, name.Text ?? "");
            main.Art.Retry(game);
            name.Text = Title = game.Title;
            name.Unfocus();
        };
        rows.Add(name);
        rows.Add(save);

        Heading("Picture");
        var choose = Theme.MakeButton("Choose a picture…");
        choose.Clicked += async (_, _) =>
        {
            await Player.GameLauncher.ChangeCoverAsync(game);
            Draw();
        };
        var original = Theme.MakeButton("Use the original");
        original.Clicked += (_, _) =>
        {
            main.Art.ResetCover(game);
            Draw();
        };
        rows.Add(choose);
        rows.Add(original);

        Heading("Settings for this game");
        var settings = Theme.MakeButton("Emulator and picture");
        settings.Clicked += async (_, _) =>
        {
            if (Player.GameLauncher.CoreFor(game.System) is { } core) await Navigation.PushAsync(new OptionsPage(core, game.Title, game.Id));
            else await DisplayAlertAsync(L.T("Settings"), L.T("No emulator for this console."), L.T("OK"));
        };
        rows.Add(settings);

        Heading("Cheats");
        var cheats = new Editor { Text = OptionStore.Get(scope, OptionStore.Cheats) ?? "", Placeholder = L.T("One code per line"), HeightRequest = 110 };
        var keep = Theme.MakeButton("Save codes");
        keep.Clicked += (_, _) =>
        {
            var codes = cheats.Text?.Trim() ?? "";
            OptionStore.Set(scope, OptionStore.Cheats, codes.Length == 0 ? null : codes);
            cheats.Unfocus();
        };
        rows.Add(cheats);
        rows.Add(keep);

        rows.Add(new Label { Text = game.LocationText, FontSize = 11, TextColor = Theme.Muted, Margin = new Thickness(0, 14) });
        Content = new ScrollView { Content = rows };

        void Heading(string text) => rows.Add(new Label { Text = L.T(text), Style = (Style)Application.Current!.Resources["Section"] });
    }

    private void Draw() => Widgets.Art(_art, _game, 64);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Draw();
    }
}
