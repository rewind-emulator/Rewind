using Rewind.Core.Services;
using Rewind.Core.Emulation;
using Rewind.Core.Updates;

namespace Rewind.Mobile.Views;

/// <summary>
/// A core's settings, for every game of its consoles or for one game. The list is what the core itself declares,
/// so each console gets exactly the settings its emulator has.
/// </summary>
public sealed class OptionsPage : ContentPage
{
    private readonly CoreComponent _core;
    private readonly string _scope;
    private readonly string? _gameScope;
    private readonly VerticalStackLayout _rows = new() { Padding = 14, Spacing = 4 };

    /// <param name="gameId">Null for the settings of the whole console.</param>
    public OptionsPage(CoreComponent core, string title, string? gameId = null)
    {
        _core = core;
        _gameScope = gameId is null ? null : OptionStore.GameScope(gameId);
        _scope = _gameScope ?? OptionStore.CoreScope(core.Key);
        Title = title;
        Content = new ScrollView { Content = _rows };
        _rows.Add(new ActivityIndicator { IsRunning = true, Color = Theme.Accent });
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        IReadOnlyList<CoreOption> options;
        try { options = await Task.Run(() => OptionStore.Declared(_core.Key, _core.LibraryPath!)); }
        catch (Exception e) { options = Array.Empty<CoreOption>(); await DisplayAlertAsync(L.T("Settings"), e.Message, L.T("OK")); }
        Build(options);
    }

    private void Build(IReadOnlyList<CoreOption> options)
    {
        _rows.Clear();
        _rows.Add(new Label
        {
            Text = _gameScope is null ? L.F("For every game played with {0}.", _core.Name) : L.T("Only for this game. Anything left alone follows the console's settings."),
            FontSize = 12, TextColor = Theme.Muted,
        });

        Heading("Picture");
        Row("Scaling", null, OptionStore.Scaling, new[] { "Fit to window", "Stretch", "Integer scale", "Original size" }.Select(s => (s, s)).ToList(), L.T("App setting"));
        Row("Filter", null, OptionStore.Filter, new[] { "Sharp pixels", "Smooth" }.Select(s => (s, s)).ToList(), L.T("App setting"));

        foreach (var group in options.GroupBy(o => o.Category).OrderBy(g => g.Key.Length == 0 ? 0 : 1))
        {
            Heading(group.Key.Length == 0 ? "Emulation" : group.Key);
            foreach (var option in group)
                Row(option.Title, option.Help, option.Key, option.Choices, L.F("Default: {0}", option.LabelOf(option.Default)));
        }

        var reset = Theme.MakeButton("Reset all to default");
        reset.Margin = new Thickness(0, 18);
        reset.Clicked += (_, _) => { OptionStore.Clear(_scope); Build(options); };
        _rows.Add(reset);
    }

    private void Heading(string text) => _rows.Add(new Label { Text = L.T(text), Style = (Style)Application.Current!.Resources["Section"] });

    private void Row(string title, string? help, string key, IReadOnlyList<(string Value, string Label)> choices, string unset)
    {
        var value = new Label { FontSize = 13, TextColor = Theme.Accent };
        void Show()
        {
            var chosen = OptionStore.Get(_scope, key);
            value.Text = chosen is null ? unset : L.T(choices.FirstOrDefault(c => c.Value == chosen).Label ?? chosen);
        }
        Show();
        var row = new VerticalStackLayout { Padding = new Thickness(6, 9), Children = { new Label { Text = L.T(title) }, value } };
        Anim.OnTap(row, async () =>
        {
            var labels = choices.Select(c => L.T(c.Label)).ToArray();
            var picked = await DisplayActionSheetAsync(help is { Length: > 0 and < 300 } ? $"{L.T(title)}\n\n{help}" : L.T(title), L.T("Cancel"), L.T("Use default"), labels);
            if (picked == L.T("Use default")) OptionStore.Set(_scope, key, null);
            else if (choices.FirstOrDefault(c => L.T(c.Label) == picked) is { Value: { } chosen }) OptionStore.Set(_scope, key, chosen);
            Show();
        });
        _rows.Add(row);
    }
}
