using Rewind.Core.Services;
using System.ComponentModel;
using Android.App;
using Android.Graphics.Drawables;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Input;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Activity;
using AndroidX.Core.View;
using Rewind.Core.Emulation;
using Rewind.Core.ViewModels;

namespace Rewind.Mobile.Player;

/// <summary>The game on the whole screen, with the on-screen controller over it.</summary>
[Activity(Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen", LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.ScreenLayout
        | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.UiMode
        | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
public sealed class PlayerActivity : ComponentActivity, InputManager.IInputDeviceListener
{
    private PlayerViewModel? _player;
    private PadView? _pad;
    private TextView? _message;
    private GameMenu? _menu;
    private volatile Rewind.Core.Emulation.PixelFrame? _last;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (GameLauncher.Current is not { Runner: { } runner } player) { Finish(); return; }
        _player = player;
        var settings = GameLauncher.Main!.Settings;

        var coreKey = GameLauncher.CoreFor(player.SystemName)?.Key ?? "";
        var choices = OptionStore.Merged(coreKey, player.Game.Id);
        var picture = new GameView(this, choices.GetValueOrDefault(OptionStore.Scaling, settings.Scaling),
            choices.GetValueOrDefault(OptionStore.Filter, settings.Filter));
        picture.UprightShare = PadView.UprightShare(player.SystemName);
        _pad = new PadView(this, player.SystemName, player.Game.Id,
            int.TryParse(choices.GetValueOrDefault(OptionStore.Controller), out var kind) ? kind : EmulationRunner.WiiNunchuk, settings, GameLauncher.Pads, OpenMenu);
        _pad.Runner = runner;
        var pad = _pad;
        runner.RewindChanged += pad.PostInvalidate;
        _message = new TextView(this) { Gravity = GravityFlags.Center, Text = player.ScreenMessage };
        _message.SetTextColor(Android.Graphics.Color.White);

        var screen = new FrameLayout(this);
        // Black around the picture, not the theme's grey.
        Window!.SetBackgroundDrawable(new ColorDrawable(Android.Graphics.Color.Black));
        screen.SetBackgroundColor(Android.Graphics.Color.Black);
        // A controller with a touchpad is also a mouse: its arrow has no place over a game.
        screen.PointerIcon = Android.Views.PointerIcon.GetSystemIcon(this, PointerIconType.Null);
        // Behind everything: where GPU cores draw, without the picture passing through the app.
        var window = new SurfaceView(this);
        window.Holder!.AddCallback(new Screen(runner));
        screen.AddView(window);
        screen.AddView(picture);
        screen.AddView(_message);
        screen.AddView(_pad);
        _menu = new GameMenu(this, player, coreKey, picture, _pad, () => Leave(runner)) { Frame = () => _last };
        screen.AddView(_menu);
        // The bar for moving the buttons about. The game stays paused under it until it is done.
        var editor = _editor = new PadEditor(this, _pad, player.SystemName);
        screen.AddView(editor);
        _menu.EditLayout = () => editor.Open(_menu.Close);
        SetContentView(screen);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);

        player.PropertyChanged += OnChanged;
        runner.FrameReady += frame =>
        {
            _last = frame;
            if (!runner.DrawsToScreen || _menu is { IsOpen: true }) picture.Show(frame);
        };
        var size = (Width: 0, Height: 0, Aspect: 0.0);
        void Place()
        {
            if (size.Width == 0 || screen.Width == 0) return;
            using var at = picture.Target(screen.Width, screen.Height, size.Width, size.Height, size.Aspect);
            var wanted = new FrameLayout.LayoutParams((int)at.Width(), (int)at.Height(), GravityFlags.Top | GravityFlags.Left)
            {
                LeftMargin = (int)at.Left, TopMargin = (int)at.Top,
            };
            if (window.LayoutParameters is FrameLayout.LayoutParams now && now.Width == wanted.Width && now.Height == wanted.Height
                && now.LeftMargin == wanted.LeftMargin && now.TopMargin == wanted.TopMargin) return;
            window.LayoutParameters = wanted;
        }
        if (Rewind.Core.Library.GameSystems.HasTouchScreen(player.SystemName))
            pad.PictureAt = (x, y, inside) =>
            {
                var (width, height, aspect) = picture.Direct ? size : _last is { } f ? (f.Width, f.Height, f.Aspect) : (0, 0, 0d);
                if (width == 0 || screen.Width == 0) return null;
                using var at = picture.Target(screen.Width, screen.Height, width, height, aspect);
                if (inside && !at.Contains(x, y)) return null;
                static short Across(float part) => (short)((Math.Clamp(part, 0, 1) * 2 - 1) * short.MaxValue);
                return (Across((x - at.Left) / at.Width()), Across((y - at.Top) / at.Height()));
            };
        runner.ScreenSizeChanged += (width, height, aspect) => RunOnUiThread(() =>
        {
            size = (width, height, aspect);
            Android.Util.Log.Info("RewindStats", $"picture {width}x{height}, shown as {aspect:0.000}:1");
            picture.Direct = true;
            picture.Show(null);
            window.Holder!.SetFixedSize(width, height); // the display scales it, at no cost to us
            Place();
        });
        screen.LayoutChange += (_, _) => screen.Post(Place);
        _menu.Opened += runner.Capture;
        _menu.Closed += () =>
        {
            if (picture.Direct) picture.Show(null);
            Place(); // the scaling may have been changed
        };
        runner.ThreadStarted = () => Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.UrgentDisplay);
        runner.Start();
        OnBackPressedDispatcher.AddCallback(this, new Back(() =>
        {
            if (_leaving) return;
            if (editor.IsOpen) editor.Finish();
            else if (_menu is { IsOpen: true }) _menu.Back();
            else OpenMenu();
        }));
    }

    [System.Runtime.InteropServices.DllImport("android")]
    private static extern IntPtr ANativeWindow_fromSurface(IntPtr env, IntPtr surface);

    private sealed class Screen(EmulationRunner runner) : Java.Lang.Object, ISurfaceHolderCallback
    {
        public void SurfaceCreated(ISurfaceHolder holder)
            => runner.SetScreen(ANativeWindow_fromSurface(Android.Runtime.JNIEnv.Handle, holder.Surface!.Handle));
        public void SurfaceChanged(ISurfaceHolder holder, Android.Graphics.Format format, int width, int height) { }
        public void SurfaceDestroyed(ISurfaceHolder holder) => runner.SetScreen(IntPtr.Zero);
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

    private PadEditor? _editor;

    private void OpenMenu()
    {
        if (_editor is not { IsOpen: true }) _menu?.Open();
    }

    private bool _leaving;

    private async void Leave(EmulationRunner runner)
    {
        if (_leaving) return;
        _leaving = true;
        // A PS2 takes seconds to hand over its state: the screen darkens and takes no touch until it is done.
        if (runner.WillSave) ShowSaving();
        await runner.SaveBeforeLeaving();
        Finish();
    }

    private void ShowSaving()
    {
        var cover = new LinearLayout(this) { Orientation = Orientation.Vertical, Clickable = true, Focusable = true };
        cover.SetGravity(GravityFlags.Center);
        cover.SetBackgroundColor(Android.Graphics.Color.Argb(217, 0, 0, 0));
        var words = new TextView(this) { Text = L.T("Saving…"), TextSize = 18, Gravity = GravityFlags.Center };
        words.SetTextColor(Android.Graphics.Color.White);
        words.SetPadding(0, 32, 0, 0);
        cover.AddView(new Android.Widget.ProgressBar(this), new LinearLayout.LayoutParams(-2, -2));
        cover.AddView(words, new LinearLayout.LayoutParams(-2, -2));
        AddContentView(cover, new ViewGroup.LayoutParams(-1, -1));
        cover.RequestFocus();
    }

    protected override void OnResume()
    {
        base.OnResume();
        var bars = WindowCompat.GetInsetsController(Window!, Window!.DecorView)!;
        bars.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        bars.Hide(WindowInsetsCompat.Type.SystemBars());
        ((InputManager)GetSystemService(Context.InputService)!).RegisterInputDeviceListener(this, null);
        ShowPad();
    }

    protected override void OnPause()
    {
        // While the screen is still there. Swiping the app away afterwards then loses nothing.
        if (!_leaving) _player?.Runner?.KeepPlace();
        ((InputManager)GetSystemService(Context.InputService)!).UnregisterInputDeviceListener(this);
        base.OnPause();
    }

    // A controller connected or lost while playing: the on-screen one gives way, or comes back.
    private void ShowPad()
    {
        if (_pad is not null) _pad.ShowsControls = GameLauncher.Pads.Names.Count == 0;
    }

    public void OnInputDeviceAdded(int deviceId) => ShowPad();
    public void OnInputDeviceChanged(int deviceId) => ShowPad();

    public void OnInputDeviceRemoved(int deviceId)
    {
        GameLauncher.Pads.Release(); // whatever it was holding
        ShowPad();
    }

    // Leaving the app must not leave the game running.
    protected override void OnStop()
    {
        base.OnStop();
        if (!IsFinishing) OpenMenu();
    }

    protected override void OnDestroy()
    {
        if (_player is not null) _player.PropertyChanged -= OnChanged;
        if (IsFinishing && _player is not null) GameLauncher.Close();
        base.OnDestroy();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (_leaving) return true;
        if (e is not null && e.KeyCode == Keycode.ButtonMode)
        {
            if (e.Action == KeyEventActions.Up) OpenMenu();
            return true;
        }
        // In the menu the controller moves around it; its B button goes back.
        if (e is not null && _menu is { IsOpen: true })
        {
            if (e.KeyCode != Keycode.ButtonB) return base.DispatchKeyEvent(e);
            if (e.Action == KeyEventActions.Up) _menu.Back();
            return true;
        }
        if (e is not null && GameLauncher.Pads.Key(e.KeyCode, e.Action == KeyEventActions.Down)) return true;
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
        => _leaving || e is not null && _menu is not { IsOpen: true } && GameLauncher.Pads.Move(e) || base.DispatchGenericMotionEvent(e);
}
