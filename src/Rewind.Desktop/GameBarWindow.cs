using Rewind.Core.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Rewind.Desktop;

/// <summary>
/// The bar with the game's name and the close button, after XEraBox. An embedded emulator is a real window that
/// hides anything drawn inside ours, so the bar is a small borderless window floating over its bottom edge.
/// The game keeps its full size.
/// </summary>
public sealed class GameBarWindow : Window
{
    private const double BarHeight = 56;
    private readonly ProcessWindowHost _host;
    private readonly Window _owner;
    private readonly DispatcherTimer _follow;

    /// <summary>False while the mouse is still.</summary>
    public bool Wanted { get; set; } = true;

    public GameBarWindow(Window owner, ProcessWindowHost host, string title, Action fullScreen, Action close)
    {
        _owner = owner;
        _host = host;

        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        CanResize = false;
        ShowActivated = false;
        Height = BarHeight;
        Background = new SolidColorBrush(Color.Parse("#101216"));

        var button = new Button { Content = L.T("Close game"), VerticalAlignment = VerticalAlignment.Center };
        button.Classes.Add("ghost");
        button.Click += (_, _) => close();
        var grow = new Button { Content = L.T("Full screen"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        grow.Classes.Add("ghost");
        grow.Click += (_, _) => fullScreen();
        var row = new DockPanel { Margin = new Thickness(20, 0) };
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        DockPanel.SetDock(grow, Dock.Right);
        row.Children.Add(grow);
        row.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        Content = row;

        _follow = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) => Follow());
        _follow.Start();
    }

    public void End()
    {
        _follow.Stop();
        Close();
    }

    // Keeps the bar on the bottom edge of the game, wherever our window is.
    private void Follow()
    {
        if (!Wanted || !_owner.IsVisible || _owner.WindowState == WindowState.Minimized
            || !_host.TryGetScreenRect(out var area) || area.Width < 50)
        {
            if (IsVisible) Hide();
            return;
        }

        var scale = _owner.RenderScaling;
        Width = area.Width / scale;
        Position = new PixelPoint(area.X, area.Y + area.Height - (int)Math.Round(BarHeight * scale));
        if (!IsVisible) Show(_owner);
    }
}
