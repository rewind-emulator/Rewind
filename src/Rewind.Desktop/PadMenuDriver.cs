using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Rewind.Core.Emulation;
using Rewind.Core.Input;
using Rewind.Core.ViewModels;

namespace Rewind.Desktop;

/// <summary>
/// Lets a controller move around the menus. It turns pad presses into the key presses the menus already
/// understand, so every screen works the same with a pad, a keyboard or the mouse and none of them needs pad code.
/// While a game runs it only listens for Select + Start, which pauses the game and brings up the bar.
/// </summary>
public sealed class PadMenuDriver : IDisposable
{
    private static readonly TimeSpan FirstRepeat = TimeSpan.FromMilliseconds(420);
    private static readonly TimeSpan NextRepeat = TimeSpan.FromMilliseconds(95);
    private const int StickDead = 16000;

    // Positions on the pad: south is the bottom button (GameButton.B), east the right one (A), and so on.
    private static readonly (GameButton Button, Key Key)[] Keys =
    {
        (GameButton.Up, Key.Up), (GameButton.Down, Key.Down), (GameButton.Left, Key.Left), (GameButton.Right, Key.Right),
        (GameButton.B, Key.Enter),   // south: accept
        (GameButton.A, Key.Escape),  // east: back
        (GameButton.Y, Key.F),       // west: favorite
        (GameButton.X, Key.I),       // north: details
        (GameButton.Start, Key.F1),   // opens the Big Picture menu
        (GameButton.L, Key.PageUp), (GameButton.R, Key.PageDown),
    };

    private readonly IGamepads _pads;
    private readonly Window _window;
    private readonly MainViewModel _main;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Dictionary<Key, DateTime> _heldSince = new();
    private readonly Dictionary<Key, DateTime> _nextAt = new();
    private bool _chordHeld;

    public PadMenuDriver(IGamepads pads, Window window, MainViewModel main)
    {
        _pads = pads;
        _window = window;
        _main = main;
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    private void Poll()
    {
        var now = DateTime.UtcNow;
        var down = new HashSet<Key>();
        var chord = false;
        for (var port = 0; port < IGamepads.Ports; port++)
        {
            var pad = _pads.Read(port);
            foreach (var (button, key) in Keys) if (pad.IsDown(button)) down.Add(key);
            if (pad.LeftX < -StickDead) down.Add(Key.Left);
            if (pad.LeftX > StickDead) down.Add(Key.Right);
            if (pad.LeftY < -StickDead) down.Add(Key.Up);
            if (pad.LeftY > StickDead) down.Add(Key.Down);
            chord |= pad.IsDown(GameButton.Select) && pad.IsDown(GameButton.Start);
        }

        if (!_window.IsActive) { _heldSince.Clear(); _nextAt.Clear(); _chordHeld = chord; return; }

        var player = _main.CurrentPage as PlayerViewModel;
        if (chord && !_chordHeld && player is not null) player.TogglePauseCommand.Execute(null);
        _chordHeld = chord;

        // A running game gets the pad; menus only listen when there is nothing to play, or the game is paused.
        if (player is { IsPaused: false }) { _heldSince.Clear(); _nextAt.Clear(); return; }
        if (chord) return;

        foreach (var key in _heldSince.Keys.Where(k => !down.Contains(k)).ToList()) { _heldSince.Remove(key); _nextAt.Remove(key); }
        foreach (var key in down)
        {
            var repeats = key is Key.Up or Key.Down or Key.Left or Key.Right;
            if (!_heldSince.ContainsKey(key))
            {
                _heldSince[key] = now;
                _nextAt[key] = now + FirstRepeat;
                Press(key);
            }
            else if (repeats && now >= _nextAt[key])
            {
                _nextAt[key] = now + NextRepeat;
                Press(key);
            }
        }
    }

    private void Press(Key key)
    {
        var target = (_window.FocusManager?.GetFocusedElement() as InputElement) ?? _window;
        // Nothing focused yet: the first press only picks a place to start.
        if (_window.FocusManager?.GetFocusedElement() is null) { _window.FocusManager?.ClearFocus(); key = Key.Tab; }
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, Source = target });
    }

    public void Dispose() => _timer.Stop();
}
