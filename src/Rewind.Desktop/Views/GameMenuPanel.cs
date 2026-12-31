using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Rewind.Core.Emulation;
using Rewind.Core.Models;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop.Views;

/// <summary>
/// The menu over a paused game, and the same settings from a game's own page. It is a stack of short pages of
/// buttons, so that a controller, the keyboard and the mouse all get through it the same way.
/// </summary>
public sealed class GameMenuPanel : Border
{
    private readonly GameItem? _game; // null for a console's settings
    private readonly string _console = "";
    private readonly string _coreKey;
    private readonly PlayerViewModel? _player;
    private readonly Action? _close;
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _backButton = new() { Content = "‹", FontSize = 18, Padding = new Thickness(14, 4), Margin = new Thickness(0, 0, 12, 0) };
    private readonly StackPanel _body = new() { Spacing = 8 };
    private Action? _back;

    /// <summary>A picture setting was changed: the view shows it at once.</summary>
    public event Action? PictureChanged;

    /// <param name="player">Null on a game's page, where only its settings are shown.</param>
    public GameMenuPanel(GameItem? game, string coreKey, PlayerViewModel? player, Action? close = null)
    {
        (_game, _coreKey, _player, _close) = (game, coreKey, player, close);
        Classes.Add("card");
        Classes.Add("menu");
        Padding = new Thickness(22);
        Width = 420;
        MaxHeight = 640;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        _backButton.Classes.Add("ghost");
        _backButton.Click += (_, _) => Back();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(_backButton, Dock.Left);
        header.Children.Add(_backButton);
        header.Children.Add(_title);
        var page = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);
        page.Children.Add(new ScrollViewer { Content = _body });
        Child = page;
        Open();
    }

    /// <summary>A console's settings, for all of its games.</summary>
    public GameMenuPanel(string console, string coreKey, Action close) : this((GameItem?)null, coreKey, null, close)
    {
        _console = console;
        Width = double.NaN;
        MaxHeight = double.PositiveInfinity;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        Open();
    }

    /// <summary>The first page again.</summary>
    public void Open()
    {
        if (_player is null) Settings();
        else Main();
    }

    /// <summary>One page up. False when already at the first.</summary>
    public bool Back()
    {
        if (_back is null) return false;
        _back();
        return true;
    }

    public void FocusFirst() => Dispatcher.UIThread.Post(
        () => _body.Children.OfType<Control>().FirstOrDefault(c => c.Focusable)?.Focus(NavigationMethod.Directional),
        DispatcherPriority.Loaded);

    private void Page(string title, Action? back)
    {
        _title.Text = L.T(title);
        _back = back;
        _backButton.IsVisible = back is not null || _close is not null;
        _body.Children.Clear();
        FocusFirst();
    }

    private void Main()
    {
        var player = _player!;
        Page(player.Title, null);
        _backButton.IsVisible = false;
        var runner = player.Runner;

        var resume = Add("Resume", null, () => player.ResumeCommand.Execute(null));
        resume.Classes.Replace(new[] { "accent" });
        resume.HorizontalContentAlignment = HorizontalAlignment.Center;

        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 8 };
        void Tile(int column, string label, Action action, bool on = false)
        {
            var tile = Make(label, null, action);
            tile.HorizontalContentAlignment = HorizontalAlignment.Center;
            tile.MinHeight = 56;
            if (on) tile.Classes.Add("on");
            Grid.SetColumn(tile, column);
            tiles.Children.Add(tile);
        }
        Tile(0, "Save", () => States(save: true));
        Tile(1, "Load", () => States(save: false));
        Tile(2, "Fast forward", () =>
        {
            if (runner is not null) runner.FastForward = !runner.FastForward;
            player.ResumeCommand.Execute(null);
        }, runner is { FastForward: true });
        _body.Children.Add(tiles);

        if (player.Discs.Count > 0) Add("Change disc", null, Discs);
        Add("Settings", "Emulator, picture, controller, cheats", Settings);
        var full = (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
            ?.MainWindow?.WindowState == WindowState.FullScreen;
        Add(full ? "Exit full screen" : "Full screen", "Also: double click, F11 or Alt+Enter", () => (TopLevel.GetTopLevel(this) as MainWindow)?.ToggleFullScreen());
        Add("Screenshot", null, Screenshot);
        Add("Restart game", null, () => { player.ResetCommand.Execute(null); player.ResumeCommand.Execute(null); });
        Add("Back to library", null, () => player.BackCommand.Execute(null));
        if (player.StatusMessage.Length > 0) Note(player.StatusMessage);
    }

    // ---- Save states, each with the picture it was taken at ----

    private static string ShotPath(SaveStore saves, int slot) => saves.StatePath(slot) + ".png";

    private void States(bool save)
    {
        var player = _player!;
        Page(save ? "Save state" : "Load state", Main);
        var saves = new SaveStore(_game!.Id);
        foreach (var slot in player.Slots)
        {
            var path = saves.StatePath(slot);
            var used = File.Exists(path);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            var shot = new Image { Width = 96, Height = 64, Stretch = Stretch.Uniform };
            if (used && File.Exists(ShotPath(saves, slot)))
            {
                using var file = File.OpenRead(ShotPath(saves, slot));
                shot.Source = Bitmap.DecodeToWidth(file, 192);
            }
            row.Children.Add(new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(6), Child = shot });
            row.Children.Add(new TextBlock
            {
                Text = $"{L.F("Slot {0}", slot)}\n{(used ? File.GetLastWriteTime(path).ToString("g") : L.T("Empty"))}",
                VerticalAlignment = VerticalAlignment.Center,
            });
            var chosen = slot;
            var button = Make("", null, () =>
            {
                player.Slot = chosen;
                if (save)
                {
                    player.SaveStateCommand.Execute(null);
                    WritePicture(ShotPath(saves, chosen));
                }
                else player.LoadStateCommand.Execute(null);
                player.ResumeCommand.Execute(null);
            });
            button.Content = row;
            _body.Children.Add(button);
        }
    }

    private bool WritePicture(string path)
    {
        if (_player?.LastFrame is not { } frame) return false;
        try
        {
            using var bitmap = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96),
                Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Opaque);
            using (var locked = bitmap.Lock())
                for (var y = 0; y < frame.Height; y++)
                    System.Runtime.InteropServices.Marshal.Copy(frame.Bgra, y * frame.Width * 4, locked.Address + y * locked.RowBytes, frame.Width * 4);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            bitmap.Save(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _player.StatusMessage = L.F("Could not save the picture: {0}", e.Message);
            return false;
        }
    }

    private void Screenshot()
    {
        var name = $"{_game!.Title} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png";
        foreach (var bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        var path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Rewind", name);
        if (WritePicture(path)) _player!.StatusMessage = L.F("Screenshot saved to {0}", path);
        Main();
    }

    private void Discs()
    {
        Page("Change disc", Main);
        foreach (var disc in _player!.Discs)
            Add(disc.Label, disc.Inserted ? "In the drive" : null, () => { disc.Insert(); _player.ResumeCommand.Execute(null); });
    }

    // ---- This game's settings ----

    private string Scope => _game is null ? OptionStore.CoreScope(_coreKey) : OptionStore.GameScope(_game.Id);

    private void Settings()
    {
        Page(_game is null ? _console : _player is null ? "Settings for this game" : "Settings", _player is null ? null : Main);
        if (_coreKey.Length > 0) Add("Emulator", null, Categories);
        Add("Picture", null, Picture);
        if (_player?.Runner is not null) Add("Controller", null, Controller);
        if (_game is not null) Add("Cheats", null, Cheats);
        Add(_game is null ? "Reset this console's settings" : "Reset this game's settings",
            _game is null ? "Back to the emulator's own" : "Back to the console's", () =>
        {
            OptionStore.Clear(Scope);
            PictureChanged?.Invoke();
            Settings();
        });
        if (_close is not null) Add(_game is null ? "All consoles" : "Done", null, _close);
    }

    private void Categories()
    {
        Page("Emulator", Settings);
        var options = OptionStore.Remembered(_coreKey);
        if (options.Count == 0) Note(_game is null
            ? "Download this console's core in Emulators & updates, and its settings appear here."
            : "Start a game of this console once, and its emulator's settings appear here.");
        foreach (var group in options.GroupBy(o => o.Category).OrderBy(g => g.Key.Length == 0 ? 0 : 1))
        {
            var name = group.Key.Length == 0 ? "Emulation" : group.Key;
            var list = group.ToList();
            Add(name, L.F("Settings: {0}", list.Count), () => Options(name, list));
        }
    }

    private void Options(string title, IReadOnlyList<CoreOption> options)
    {
        Page(title, Categories);
        var values = OptionStore.Merged(_coreKey, _game?.Id ?? "");
        foreach (var option in options)
        {
            var current = values.GetValueOrDefault(option.Key, option.Default);
            Add(option.Title, option.LabelOf(current), () => Choose(option.Title, option.Choices, current, value =>
            {
                OptionStore.Set(Scope, option.Key, value);
                _player?.Runner?.SetOption(option.Key, value);
            }, () => Options(title, options)));
        }
        if (_player is not null) Note("Some settings only take effect when the game is started again.");
    }

    private void Picture()
    {
        Page("Picture", Settings);
        var values = OptionStore.Merged(_coreKey, _game?.Id ?? "");
        void Item(string title, string key, string[] choices)
        {
            var current = values.GetValueOrDefault(key);
            Add(title, current ?? "As in the app's settings", () => Choose(title, choices.Select(c => (c, c)).ToList(), current ?? "", value =>
            {
                OptionStore.Set(Scope, key, value);
                PictureChanged?.Invoke();
            }, Picture));
        }
        Item("Scaling", OptionStore.Scaling, new[] { "Fit to window", "Stretch", "Integer scale", "Original size" });
        Item("Filter", OptionStore.Filter, new[] { "Sharp pixels", "Smooth" });
    }

    private void Controller()
    {
        Page("Controller", Settings);
        var kinds = _player!.Runner!.Controllers;
        if (kinds.Count < 2) { Note("This console has one kind of controller."); return; }
        var chosen = OptionStore.Get(Scope, OptionStore.Controller);
        foreach (var kind in kinds)
            Add(kind.Name, kind.Id.ToString() == chosen ? "Chosen" : null, () =>
            {
                OptionStore.Set(Scope, OptionStore.Controller, kind.Id.ToString());
                _player.Runner?.SetController(kind.Id);
                Controller();
            });
    }

    private void Cheats()
    {
        Page("Cheats", Settings);
        var box = new TextBox
        {
            Text = OptionStore.Get(Scope, OptionStore.Cheats) ?? "", Watermark = L.T("One code per line"),
            AcceptsReturn = true, MinHeight = 120,
        };
        _body.Children.Add(box);
        Add("Use these codes", "As the console's emulator reads them", () =>
        {
            var codes = box.Text?.Trim() ?? "";
            OptionStore.Set(Scope, OptionStore.Cheats, codes.Length == 0 ? null : codes);
            _player?.Runner?.SetCheats(codes);
            Settings();
        });
    }

    // ---- Pieces ----

    private void Choose(string title, IReadOnlyList<(string Value, string Label)> choices, string current, Action<string> chosen, Action back)
    {
        Page(title, back);
        foreach (var (value, label) in choices)
        {
            var button = Add(label, null, () => { chosen(value); back(); });
            if (value == current) button.Classes.Add("on");
        }
    }

    private void Note(string text)
    {
        var note = new TextBlock { Text = L.T(text), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        note.Classes.Add("muted");
        note.Classes.Add("small");
        _body.Children.Add(note);
    }

    private Button Add(string title, string? detail, Action action)
    {
        var button = Make(title, detail, action);
        _body.Children.Add(button);
        return button;
    }

    private static Button Make(string title, string? detail, Action action)
    {
        title = L.T(title);
        if (detail is not null) detail = L.T(detail);
        object content = title;
        if (detail is not null)
        {
            var sub = new TextBlock { Text = detail, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap };
            content = new StackPanel { Spacing = 2, Children = { new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, sub } };
        }
        var button = new Button
        {
            Content = content, Padding = new Thickness(16, 12), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        button.Classes.Add("ghost");
        button.Click += (_, _) => action();
        return button;
    }
}
