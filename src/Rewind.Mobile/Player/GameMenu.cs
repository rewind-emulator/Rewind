using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Rewind.Core.Emulation;
using Rewind.Core.Services;
using Rewind.Core.ViewModels;
using Button = Android.Widget.Button;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using ScrollView = Android.Widget.ScrollView;
using View = Android.Views.View;
using Switch = Android.Widget.Switch;

namespace Rewind.Mobile.Player;

/// <summary>
/// What comes up over a paused game: states with pictures, speed, screenshot, cheats, and the core's settings,
/// changed live and kept for this game. It works with touch and with a controller.
/// </summary>
public sealed class GameMenu : FrameLayout
{
    private readonly Activity _activity;
    private readonly PlayerViewModel _player;
    private readonly string _coreKey;
    private readonly GameView _picture;
    private readonly PadView _pad;
    private readonly Action _quit;
    private readonly LinearLayout _body;
    private readonly TextView _title;
    private readonly float _dp;
    private Action _back;

    public Func<PixelFrame?> Frame { get; set; } = () => null;
    /// <summary>Shows the bar for moving the touch buttons.</summary>
    public Action? EditLayout { get; set; }
    public event Action? Opened;
    public event Action? Closed;
    public bool IsOpen => Visibility == ViewStates.Visible;

    public GameMenu(Activity activity, PlayerViewModel player, string coreKey, GameView picture, PadView pad, Action quit) : base(activity)
    {
        (_activity, _player, _coreKey, _picture, _pad, _quit) = (activity, player, coreKey, picture, pad, quit);
        _dp = activity.Resources!.DisplayMetrics!.Density;
        _back = Close;
        Visibility = ViewStates.Gone;
        // Light enough for the blurred game to show through; darker where there is no blur.
        SetBackgroundColor(Color.Argb(Blur.Supported ? 80 : 150, 0, 0, 0));
        Click += (_, _) => Close();

        var card = new LinearLayout(activity) { Orientation = Orientation.Vertical, Clickable = true };
        card.SetPadding(Dp(16), Dp(14), Dp(16), Dp(16));
        var glass = Parse(Theme.Current.Raised);
        var pane = Rounded(Color.Argb(Blur.Supported ? 215 : 255, glass.R, glass.G, glass.B), 22);
        pane.SetStroke(Dp(1), Color.Argb(38, 255, 255, 255));
        card.Background = pane;
        _title = Text("", 18, Parse(Theme.Current.Text));
        _title.SetPadding(Dp(12), 0, 0, 0);
        var header = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(0, 0, 0, Dp(10));
        var back = Flat("‹ Back", () => _back());
        header.AddView(back, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(40)));
        header.AddView(_title);
        card.AddView(header);
        _body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var scroll = new ScrollView(activity);
        scroll.AddView(_body);
        card.AddView(scroll);
        var at = new LayoutParams(Dp(460), ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
        at.SetMargins(Dp(14), Dp(20), Dp(14), Dp(20));
        AddView(card, at);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        // Not wider than the screen, whichever way it is held.
        var width = MeasureSpec.GetSize(widthMeasureSpec) - Dp(28);
        if (GetChildAt(0) is { LayoutParameters: { } size }) size.Width = Math.Min(width, Dp(460));
        base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
    }

    public void Open()
    {
        if (IsOpen) return;
        _player.IsPaused = true;
        GameLauncher.Pads.Release();
        Blur.Set(_picture, 22);
        Blur.Set(_pad, 14);
        Visibility = ViewStates.Visible;
        Alpha = 0;
        Animate()!.Alpha(1)!.SetDuration(140)!.Start();
        Main();
        Opened?.Invoke();
    }

    public void Close()
    {
        Visibility = ViewStates.Gone;
        Blur.Set(_picture, 0);
        Blur.Set(_pad, 0);
        _player.IsPaused = false;
        Closed?.Invoke();
    }

    /// <summary>One level up, or back to the game.</summary>
    public void Back() => _back();

    // The menu gets out of the way but the game stays paused; closing it afterwards carries on.
    private void MoveButtons()
    {
        Visibility = ViewStates.Gone;
        Blur.Set(_picture, 0);
        Blur.Set(_pad, 0);
        EditLayout?.Invoke();
    }

    private void Page(string title, Action back)
    {
        _title.Text = L.T(title);
        _back = back;
        _body.RemoveAllViews();
    }

    // Resume, the three things done most, then a short list.
    private void Main()
    {
        Page(_player.Title, Close);
        var runner = _player.Runner;

        var resume = Flat("Resume", Close);
        resume.Background = Focusable(Parse(Theme.Current.Accent));
        resume.SetTextColor(Color.White);
        resume.TextSize = 15;
        resume.SetMinHeight(Dp(52));
        Add(resume);

        var row = new LinearLayout(_activity);
        void Tile(string label, Action action, bool on = false)
        {
            var tile = Flat(label, action);
            tile.SetMinHeight(Dp(56));
            if (on) tile.Background = Focusable(Parse(Theme.Current.Selected));
            var size = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1);
            size.SetMargins(Dp(4), Dp(4), Dp(4), Dp(4));
            row.AddView(tile, size);
        }
        Tile("Save", () => States(save: true));
        Tile("Load", () => States(save: false));
        Tile("Fast forward", () =>
        {
            if (runner is not null) runner.FastForward = !runner.FastForward;
            Close();
        }, runner is { FastForward: true });
        _body.AddView(row);

        if (_player.Discs.Count > 0) Add(Line("Change disc", "", Discs));
        Add(Line("Settings", "", Settings));
        Add(Line("Screenshot", "", Screenshot));
        Add(Line("Restart game", "", () => { _player.ResetCommand.Execute(null); Close(); }));
        var quit = Line("Quit game", "", _quit);
        quit.SetTextColor(Parse("#E5534B"));
        Add(quit);
        resume.RequestFocus();
    }

    private void Discs()
    {
        Page("Change disc", Main);
        foreach (var disc in _player.Discs)
            Add(Line(disc.Label, disc.Inserted ? "In the drive" : "", () => { disc.Insert(); Close(); }));
    }

    private void Settings()
    {
        Page("Settings", Main);
        Add(Line("Emulator", "", Categories));
        Add(Line("Picture", "", Picture));
        Add(Line("Controller", "", Controller));
        Add(Line("Touch buttons", "Layout, size, opacity", Touch));
        Add(Line("Cheats", "", Cheats));
    }

    // ---- Save states, with the picture each was taken at ----

    private string ShotPath(SaveStore saves, int slot) => saves.StatePath(slot) + ".png";

    private void States(bool save)
    {
        Page(save ? "Save state" : "Load state", Main);
        var saves = new SaveStore(_player.Game.Id);
        foreach (var slot in _player.Slots)
        {
            var used = File.Exists(saves.StatePath(slot));
            var line = new LinearLayout(_activity) { Orientation = Orientation.Horizontal, Focusable = true, Clickable = true };
            line.SetGravity(GravityFlags.CenterVertical);
            line.Background = Rounded(Parse(Theme.Current.Button), 12);
            line.SetPadding(Dp(8), Dp(8), Dp(8), Dp(8));
            var shot = new ImageView(_activity);
            shot.SetBackgroundColor(Color.Black);
            if (used && File.Exists(ShotPath(saves, slot))) shot.SetImageBitmap(BitmapFactory.DecodeFile(ShotPath(saves, slot)));
            line.AddView(shot, new LinearLayout.LayoutParams(Dp(96), Dp(64)));
            var when = used ? File.GetLastWriteTime(saves.StatePath(slot)).ToString("g") : L.T("Empty");
            var text = Text($"{L.F("Slot {0}", slot)}\n{when}", 14, Parse(Theme.Current.Text));
            text.SetPadding(Dp(14), 0, 0, 0);
            line.AddView(text);
            var chosen = slot;
            line.Click += (_, _) =>
            {
                _player.Slot = chosen;
                if (save)
                {
                    _player.SaveStateCommand.Execute(null);
                    if (Picture(Frame()) is { } picture) Write(picture, ShotPath(saves, chosen));
                }
                else _player.LoadStateCommand.Execute(null);
                Close();
            };
            Add(line);
        }
    }

    private static Bitmap? Picture(PixelFrame? frame)
    {
        if (frame is null) return null;
        var colors = new int[frame.Width * frame.Height];
        Buffer.BlockCopy(frame.Bgra, 0, colors, 0, frame.Bgra.Length); // BGRA bytes are Android's ARGB numbers
        return Bitmap.CreateBitmap(colors, frame.Width, frame.Height, Bitmap.Config.Argb8888!);
    }

    private void Write(Bitmap picture, string path)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            using var file = File.Create(path);
            picture.Compress(Bitmap.CompressFormat.Png!, 100, file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say(L.F("Could not save the picture: {0}", e.Message)); }
    }

    private void Screenshot()
    {
        if (Picture(Frame()) is not { } picture) { Say("There is no picture yet."); return; }
        var name = $"{_player.Title} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png";
        foreach (var bad in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var values = new ContentValues();
            values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, name);
            values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "image/png");
            values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, "Pictures/Rewind");
            var uri = _activity.ContentResolver!.Insert(Android.Provider.MediaStore.Images.Media.ExternalContentUri!, values);
            if (uri is null) { Say("Could not save the picture."); return; }
            using var to = _activity.ContentResolver.OpenOutputStream(uri)!;
            picture.Compress(Bitmap.CompressFormat.Png!, 100, to);
        }
        else Write(picture, System.IO.Path.Combine(_activity.GetExternalFilesDir("Screenshots")!.AbsolutePath, name));
        Say("Screenshot saved.");
        Close();
    }

    // ---- The core's settings, live, for this game ----

    private void Categories()
    {
        Page("Emulator", Settings);
        var options = OptionStore.Remembered(_coreKey);
        if (options.Count == 0) Add(Text("This emulator has no settings.", 14, Parse(Theme.Current.Muted)));
        foreach (var group in options.GroupBy(o => o.Category).OrderBy(g => g.Key.Length == 0 ? 0 : 1))
        {
            var name = group.Key.Length == 0 ? "Emulation" : group.Key;
            var list = group.ToList();
            Add(Line(name, L.F("Settings: {0}", list.Count), () => Options(name, list)));
        }
        Add(Line("Reset this game's settings", "Takes effect the next time it starts", () =>
        {
            OptionStore.Clear(OptionStore.GameScope(_player.Game.Id));
            Say("This game follows the console's settings again.");
        }));
    }

    private void Options(string title, IReadOnlyList<CoreOption> options)
    {
        Page(title, Categories);
        var values = OptionStore.Merged(_coreKey, _player.Game.Id);
        foreach (var option in options)
        {
            var current = values.GetValueOrDefault(option.Key, option.Default);
            Add(Line(option.Title, option.LabelOf(current), () => Choose(option.Title, option.Choices, current, value =>
            {
                OptionStore.Set(OptionStore.GameScope(_player.Game.Id), option.Key, value);
                _player.Runner?.SetOption(option.Key, value);
                Options(title, options);
            })));
        }
        Add(Text("Some settings only take effect when the game is started again.", 12, Parse(Theme.Current.Muted)));
    }

    private void Picture()
    {
        Page("Picture", Settings);
        void Item(string title, string key, string current, string[] choices, Action<string> apply)
            => Add(Line(title, current, () => Choose(title, choices.Select(c => (c, c)).ToList(), current, value =>
            {
                OptionStore.Set(OptionStore.GameScope(_player.Game.Id), key, value);
                apply(value);
                Picture();
            })));
        Item("Scaling", OptionStore.Scaling, _picture.Scaling, new[] { "Fit to window", "Stretch", "Integer scale", "Original size" }, v => _picture.Scaling = v);
        Item("Filter", OptionStore.Filter, _picture.Filter, new[] { "Sharp pixels", "Smooth" }, v => _picture.Filter = v);
    }

    private void Controller()
    {
        Page("Controller", Settings);
        var kinds = _player.Runner?.Controllers ?? Array.Empty<ControllerKind>();
        if (kinds.Count < 2) Add(Text("This console has one kind of controller.", 14, Parse(Theme.Current.Muted)));
        else
        {
            var scope = OptionStore.GameScope(_player.Game.Id);
            var chosen = OptionStore.Get(scope, OptionStore.Controller);
            foreach (var kind in kinds)
            {
                var id = kind.Id.ToString();
                Add(Line(kind.Name, id == chosen ? "Chosen" : "", () =>
                {
                    OptionStore.Set(scope, OptionStore.Controller, id);
                    _player.Runner?.SetController(kind.Id);
                    _pad.Use(kind.Id);
                    Controller();
                }));
            }
        }
    }

    private void Touch()
    {
        Page("Touch controls", Settings);
        var settings = GameLauncher.Main!.Settings;
        Add(Line("Move and resize buttons", "For this console, or only this game", MoveButtons));
        void Slider(string title, double min, double max, double value, Action<double> set)
        {
            Add(Text(title, 14, Parse(Theme.Current.Text)));
            var bar = new SeekBar(_activity) { Max = 100, Progress = (int)((value - min) / (max - min) * 100) };
            bar.ProgressChanged += (_, e) =>
            {
                if (!e.FromUser) return;
                set(min + (max - min) * e.Progress / 100);
                _pad.Rebuild();
            };
            Add(bar);
        }
        Slider("Size", 0.7, 1.3, settings.TouchScale, v => settings.TouchScale = v);
        Slider("Opacity", 0.2, 1, settings.TouchOpacity, v => settings.TouchOpacity = v);
        var shake = new Switch(_activity) { Text = L.T("Vibrate on press"), Checked = settings.TouchHaptics };
        shake.SetTextColor(Parse(Theme.Current.Text));
        shake.CheckedChange += (_, e) => settings.TouchHaptics = e.IsChecked;
        Add(shake);
        var show = new Switch(_activity) { Text = L.T("Show the buttons"), Checked = _pad.ShowsControls };
        show.SetTextColor(Parse(Theme.Current.Text));
        show.CheckedChange += (_, e) => { _pad.ShowsControls = e.IsChecked; _pad.Invalidate(); };
        Add(show);
    }

    private void Cheats()
    {
        Page("Cheats", Settings);
        var scope = OptionStore.GameScope(_player.Game.Id);
        var box = new EditText(_activity) { Text = OptionStore.Get(scope, OptionStore.Cheats) ?? "", Hint = L.T("One code per line") };
        box.SetMinLines(4);
        box.Gravity = GravityFlags.Top;
        box.SetTextColor(Parse(Theme.Current.Text));
        box.SetHintTextColor(Parse(Theme.Current.Muted));
        Add(box);
        Add(Line("Use these codes", "Game Genie, Action Replay and the like, as the console's emulator reads them", () =>
        {
            var codes = box.Text?.Trim() ?? "";
            OptionStore.Set(scope, OptionStore.Cheats, codes.Length == 0 ? null : codes);
            _player.Runner?.SetCheats(codes);
            Close();
        }));
    }

    // ---- Pieces ----

    private void Choose(string title, IReadOnlyList<(string Value, string Label)> choices, string current, Action<string> chosen)
    {
        var at = choices.ToList().FindIndex(c => c.Value == current);
        new AlertDialog.Builder(_activity, Theme.Current.Dark ? Android.Resource.Style.ThemeDeviceDefaultDialogAlert : Android.Resource.Style.ThemeDeviceDefaultLightDialogAlert)!
            .SetTitle(title)!
            .SetSingleChoiceItems(choices.Select(c => c.Label).ToArray(), at, (dialog, e) =>
            {
                ((IDialogInterface)dialog!).Dismiss();
                chosen(choices[e.Which].Value);
            })!
            .Show();
    }

    private void Add(View view)
    {
        var size = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        size.SetMargins(Dp(4), Dp(4), Dp(4), Dp(4));
        _body.AddView(view, size);
    }

    private Button Line(string title, string detail, Action action)
    {
        var button = Flat(detail.Length == 0 ? L.T(title) : $"{L.T(title)}\n{L.T(detail)}", action);
        button.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
        button.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));
        return button;
    }

    private Button Flat(string text, Action action)
    {
        var button = new Button(_activity) { Text = L.T(text) };
        button.SetAllCaps(false);
        button.SetTextColor(Parse(Theme.Current.Text));
        button.TextSize = Theme.Pixel ? 14 * Theme.PixelScale : 14;
        if (PixelFace is { } face) button.Typeface = face;
        button.Background = Focusable(Parse(Theme.Current.Button));
        button.StateListAnimator = null;
        button.Click += (_, _) => action();
        return button;
    }

    // A controller has to show where it is.
    private StateListDrawable Focusable(Color color)
    {
        var states = new StateListDrawable();
        states.AddState(new[] { Android.Resource.Attribute.StateFocused }, Rounded(Parse(Theme.Current.Selected), 12));
        states.AddState(new[] { Android.Resource.Attribute.StatePressed }, Rounded(Parse(Theme.Current.Selected), 12));
        states.AddState(Array.Empty<int>(), Rounded(color, 12));
        return states;
    }

    private GradientDrawable Rounded(Color color, int radius)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Dp(radius));
        return shape;
    }

    private TextView Text(string text, float size, Color color)
    {
        var view = new TextView(_activity) { Text = L.T(text), TextSize = Theme.Pixel ? size * Theme.PixelScale : size };
        if (PixelFace is { } face) view.Typeface = face;
        view.SetTextColor(color);
        return view;
    }

    private Typeface? PixelFace => Theme.Pixel ? Typeface.CreateFromAsset(_activity.Assets, Theme.PixelFile) : null;
    private void Say(string message) => Toast.MakeText(_activity, L.T(message), ToastLength.Short)?.Show();
    private static Color Parse(string hex) => Color.ParseColor(hex);
    private int Dp(int value) => (int)(value * _dp);
}
