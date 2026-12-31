using Rewind.Core.Library;
using Rewind.Core.Services;

namespace Rewind.Mobile.Views;

/// <summary>The saves folder and the BIOS folder, with what was found in it: on the first screen and in the settings.</summary>
public sealed class StorageChoices : VerticalStackLayout
{
    private readonly GameCatalog _catalog;

    public StorageChoices(GameCatalog catalog)
    {
        _catalog = catalog;
        Spacing = 10;
        void Changed() => MainThread.BeginInvokeOnMainThread(Show);
        Loaded += (_, _) => { _catalog.Changed += Changed; Show(); };
        Unloaded += (_, _) => _catalog.Changed -= Changed;
        Show();
    }

    private void Show()
    {
        Clear();
        var reset = _catalog.SavesFolder is null ? null : Make("Use the default", () => _catalog.ResetSavesFolderCommand.Execute(null));
        Row("Saves folder", _catalog.SavesFolder ?? L.T("Kept inside Rewind"),
            Make("Choose", () => _catalog.ChooseSavesFolderCommand.Execute(null)), reset);
        if (SaveHome.Moving) Add(new Label { Text = L.T("Moving your saves… Keep Rewind open."), FontSize = 13, TextColor = Theme.Accent });
        Row("BIOS folder", _catalog.BiosFolder ?? L.T("Not chosen: your games folders are searched"),
            Make("Choose", () => _catalog.ChooseBiosFolderCommand.Execute(null)),
            Make("Rescan", () => _catalog.ScanCommand.Execute(null)));
        Add(new Label { Text = L.T("Put every console's files in this folder; Rewind finds them by itself."), FontSize = 12, TextColor = Theme.Muted });
        foreach (var row in BiosStatus.Read())
        {
            var line = !row.Found ? $"—  {row.Console}: {L.T("Not found")} ({row.Files})"
                : $"✓  {row.Console}\n     {row.Source ?? L.T("Copied earlier; not in your folders now")}";
            Add(new Label { Text = line, FontSize = 13, TextColor = row.Found ? Theme.Text : Theme.Muted });
        }
    }

    private static Button Make(string text, Action action)
    {
        var button = Theme.MakeButton(text);
        button.Clicked += (_, _) => action();
        return button;
    }

    private void Row(string title, string detail, params Button?[] buttons)
    {
        Add(new Label { Text = L.T(title), TextColor = Theme.Text });
        Add(new Label { Text = detail, FontSize = 12, TextColor = Theme.Muted, Margin = new Thickness(0, -8, 0, 0) });
        var side = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, -4, 0, 4) };
        foreach (var button in buttons.OfType<Button>()) side.Add(button);
        Add(side);
    }
}
