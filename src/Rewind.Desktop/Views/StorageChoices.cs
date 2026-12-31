using Rewind.Core.Library;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rewind.Core.Services;

namespace Rewind.Desktop.Views;

/// <summary>The saves folder and the BIOS folder, with what was found in it: on the first screen and in the settings.</summary>
public sealed class StorageChoices : UserControl
{
    private readonly GameCatalog _catalog;
    private readonly StackPanel _rows = new() { Spacing = 8 };

    public StorageChoices(GameCatalog catalog)
    {
        _catalog = catalog;
        Content = _rows;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _catalog.Changed += Show;
        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _catalog.Changed -= Show;
        base.OnDetachedFromVisualTree(e);
    }

    private void Show()
    {
        _rows.Children.Clear();
        var reset = _catalog.SavesFolder is null ? null : Make("Use the default", () => _catalog.ResetSavesFolderCommand.Execute(null));
        Row("Saves folder", _catalog.SavesFolder ?? L.T("Kept inside Rewind"),
            Make("Choose", () => _catalog.ChooseSavesFolderCommand.Execute(null)), reset);
        if (SaveHome.Moving) Words(L.T("Moving your saves… Keep Rewind open."), null);
        Row("BIOS folder", _catalog.BiosFolder ?? L.T("Not chosen: your games folders are searched"),
            Make("Choose", () => _catalog.ChooseBiosFolderCommand.Execute(null)),
            Make("Rescan", () => _catalog.ScanCommand.Execute(null)));
        Words(L.T("Put every console's files in this folder; Rewind finds them by itself."), "muted");
        foreach (var row in BiosStatus.Read())
        {
            var line = !row.Found ? $"—  {row.Console}: {L.T("Not found")} ({row.Files})"
                : $"✓  {row.Console}\n     {row.Source ?? L.T("Copied earlier; not in your folders now")}";
            Words(line, row.Found ? null : "muted");
        }
    }

    private static Button Make(string text, Action action)
    {
        var button = new Button { Content = L.T(text), Classes = { "ghost" } };
        button.Click += (_, _) => action();
        return button;
    }

    private TextBlock Words(string text, string? style)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (style is not null) block.Classes.Add(style);
        _rows.Children.Add(block);
        return block;
    }

    private void Row(string title, string detail, params Button?[] buttons)
    {
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = L.T(title) },
                new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Classes = { "muted" } },
            },
        };
        var side = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        side.Children.AddRange(buttons.OfType<Button>());
        Grid.SetColumn(side, 1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Children = { text, side } };
        _rows.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(14), Child = grid });
    }
}
