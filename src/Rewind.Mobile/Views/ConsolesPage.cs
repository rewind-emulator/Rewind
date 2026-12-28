using Rewind.Core.Updates;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Views;

/// <summary>Every console that can be played; choosing one opens its emulator's settings.</summary>
public sealed class ConsolesPage : ContentPage
{
    public ConsolesPage(MainViewModel main)
    {
        Title = "Consoles";
        var rows = new VerticalStackLayout { Padding = 14, Spacing = 2 };
        foreach (var core in main.Updates.Components.Select(i => i.Component).OfType<CoreComponent>())
        {
            var row = new VerticalStackLayout
            {
                Padding = new Thickness(8, 11),
                Children =
                {
                    new Label { Text = string.Join(", ", core.Systems), FontSize = 15 },
                    new Label { Text = core.Name, FontSize = 12, TextColor = Theme.Muted },
                },
            };
            Anim.OnTap(row, () => Navigation.PushAsync(new OptionsPage(core, core.Systems[0])));
            rows.Add(row);
        }
        Content = new ScrollView { Content = rows };
    }
}
