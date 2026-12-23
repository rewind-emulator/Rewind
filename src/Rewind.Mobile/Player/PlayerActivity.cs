using System.ComponentModel;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Activity;
using AndroidX.Core.View;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Player;

/// <summary>The game on the whole screen, with the on-screen controller over it.</summary>
[Activity(Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen", LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode
        | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
public sealed class PlayerActivity : ComponentActivity
{
    private PlayerViewModel? _player;
    private PadView? _pad;
    private TextView? _message;
    private AlertDialog? _menu;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (GameLauncher.Current is not { Runner: { } runner } player) { Finish(); return; }
        _player = player;
        var settings = GameLauncher.Main!.Settings;

        var picture = new GameView(this, settings);
        _pad = new PadView(this, player.SystemName, settings, GameLauncher.Pads, OpenMenu);
        _message = new TextView(this) { Gravity = GravityFlags.Center, Text = player.ScreenMessage };
        _message.SetTextColor(Android.Graphics.Color.White);

        var screen = new FrameLayout(this);
        screen.AddView(picture);
        screen.AddView(_message);
        screen.AddView(_pad);
        SetContentView(screen);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);

        player.PropertyChanged += OnChanged;
        runner.FrameReady += picture.Show;
        runner.Start();
        OnBackPressedDispatcher.AddCallback(this, new Back(OpenMenu));
    }

    private sealed class Back(Action action) : OnBackPressedCallback(true)
    {
        public override void HandleOnBackPressed() => action();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_player is null) return;
        if (e.PropertyName == nameof(PlayerViewModel.StatusMessage))
            Toast.MakeText(this, _player.StatusMessage, ToastLength.Short)?.Show();
        if (e.PropertyName == nameof(PlayerViewModel.ScreenMessage) && _message is not null)
            _message.Text = _player.ScreenMessage;
    }

    private void OpenMenu()
    {
        if (_player is null || _menu is { IsShowing: true }) return;
        _player.IsPaused = true;
        GameLauncher.Pads.Release();
        var items = new[] { "Resume", $"Save state (slot {_player.Slot})", $"Load state (slot {_player.Slot})", "Next slot", "Reset", "Quit game" };
        _menu = new AlertDialog.Builder(this, Android.Resource.Style.ThemeDeviceDefaultDialogAlert)!
            .SetTitle(_player.Title)!
            .SetItems(items, (_, chosen) =>
            {
                switch (chosen.Which)
                {
                    case 1: _player.SaveStateCommand.Execute(null); break;
                    case 2: _player.LoadStateCommand.Execute(null); break;
                    case 3: _player.NextSlotCommand.Execute(null); break;
                    case 4: _player.ResetCommand.Execute(null); break;
                    case 5: Finish(); return;
                }
                _player.IsPaused = false;
                if (chosen.Which == 3) new Handler(Looper.MainLooper!).Post(OpenMenu); // show the new slot
            })!
            .Create()!;
        _menu.CancelEvent += (_, _) => _player.IsPaused = false;
        _menu.Show();
    }

    protected override void OnResume()
    {
        base.OnResume();
        var bars = WindowCompat.GetInsetsController(Window!, Window!.DecorView)!;
        bars.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        bars.Hide(WindowInsetsCompat.Type.SystemBars());
        if (_pad is not null)
        {
            _pad.ShowsControls = GameLauncher.Pads.Names.Count == 0;
            _pad.Invalidate();
        }
    }

    // Leaving the app must not leave the game running.
    protected override void OnStop()
    {
        base.OnStop();
        if (!IsFinishing) OpenMenu();
    }

    protected override void OnDestroy()
    {
        _menu?.Dismiss();
        if (_player is not null) _player.PropertyChanged -= OnChanged;
        if (IsFinishing && _player is not null) GameLauncher.Close();
        base.OnDestroy();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is not null && e.KeyCode == Keycode.ButtonMode)
        {
            if (e.Action == KeyEventActions.Up) OpenMenu();
            return true;
        }
        if (e is not null && GameLauncher.Pads.Key(e.KeyCode, e.Action == KeyEventActions.Down)) return true;
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
        => e is not null && GameLauncher.Pads.Move(e) || base.DispatchGenericMotionEvent(e);
}
