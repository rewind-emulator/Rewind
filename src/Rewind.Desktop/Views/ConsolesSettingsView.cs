using Rewind.Core.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Rewind.Core.Emulation;
using Rewind.Core.Library;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

/// <summary>The consoles by maker; choosing one shows its settings in the list's place.</summary>
public sealed class ConsolesSettingsView : UserControl
{
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        List();
    }

    private void List()
    {
        if (DataContext is not ConsolesSettingsViewModel vm) return;
        var rows = new StackPanel { Spacing = 6 };
        var title = new TextBlock { Text = L.T("Consoles") };
        title.Classes.Add("h1");
        rows.Children.Add(title);
        foreach (var maker in vm.Consoles.GroupBy(c => c.Maker))
        {
            rows.Children.Add(new TextBlock { Text = maker.Key, FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 16, 0, 2) });
            foreach (var console in maker) rows.Children.Add(Row(console));
        }
        Content = rows;
    }

    private Button Row(ConsoleEntry console)
    {
        var detail = new TextBlock { Text = console.Detail, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap };
        var name = new StackPanel { Spacing = 2, Children = { new TextBlock { Text = console.System }, detail } };
        var mark = new Border
        {
            Width = 6, CornerRadius = new CornerRadius(3), Background = Brush.Parse(console.Color), Margin = new Thickness(0, 0, 14, 0),
        };
        var content = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left);
        content.Children.Add(mark);
        content.Children.Add(name);
        var button = new Button
        {
            Content = content, Padding = new Thickness(14, 10), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        button.Classes.Add("ghost");
        button.Click += async (_, _) => await ShowAsync(console, button);
        return button;
    }

    // The core is asked for its settings off the UI thread; asking once is enough, they are remembered.
    private async Task ShowAsync(ConsoleEntry console, Button button)
    {
        button.IsEnabled = false;
        string? failure = null;
        if (console.Core.LibraryPath is { } path)
        {
            try { await Task.Run(() => OptionStore.Declared(console.Core.Key, path)); }
            catch (Exception e) { failure = e.Message; }
        }
        var panel = new GameMenuPanel(console.System, console.Core.Key, List);
        var page = new StackPanel { Spacing = 8 };
        if (failure is not null) page.Children.Add(new TextBlock { Text = failure, TextWrapping = TextWrapping.Wrap });
        page.Children.Add(panel);
        Content = page;
    }
}
