using Android.Content;
using Android.Graphics;
using Android.Views;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;
using View = Android.Views.View;
using Rewind.Core.Emulation;
using Rewind.Core.Input;
using Rewind.Core.Services;

namespace Rewind.Mobile.Player;

/// <summary>
/// The on-screen controller. Every touch event works out the whole state again from the fingers that are
/// down, so sliding from one button to the next and pressing several at once need no special cases.
/// </summary>
public sealed class PadView : View
{
    private enum Kind { Button, Dpad, Stick, RightStick, Menu, Rewind }

    private sealed record Control(Kind Kind, float X, float Y, float Radius, string Label = "", GameButton Button = default, string? Color = null,
        bool Face = false, float Wide = 0, float Tall = 0); // Wide and Tall are half sizes; 0 means round

    private PadDesign _design;
    private readonly string _system;
    private readonly AppSettings _settings;
    private readonly AndroidGamepads _pads;
    private readonly Action _menu;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly List<Control> _controls = new();
    private readonly bool _playStation;
    private readonly Paint _ring = new(PaintFlags.AntiAlias);
    private readonly Dictionary<string, Bitmap?> _pictures = new();
    private readonly Paint _image = new(PaintFlags.AntiAlias | PaintFlags.FilterBitmap);
    private PadState _state;
    private int _down; // as touched, C buttons included
    // Which finger holds which stick or d-pad. It keeps it, wherever it goes, until it is lifted.
    private readonly Dictionary<int, Control> _held = new();

    // The user's own arrangement: how far each control was moved, as parts of the screen, and how much it was
    // resized. Kept for every game of the console, or for one game; upright and flat apart.
    private readonly record struct Change(float X, float Y, float Size);

    private readonly Dictionary<string, Change> _changes = new();
    private readonly List<Control> _defaults = new();
    private string _consoleScope = "";
    private readonly string _gameScope;
    private bool _editing, _thisGameOnly;
    private int _chosen = -1, _dragger = -1;
    private float _grabX, _grabY;

    private string LayoutKey => Height > Width ? "rewind_pad_upright" : "rewind_pad_flat";

    private static string Id(Control c) => c.Kind == Kind.Button ? c.Label : "#" + c.Kind;

    /// <summary>Fingers move the controls about, and the game hears nothing.</summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            _editing = value;
            _chosen = _dragger = -1;
            Release();
            Invalidate();
        }
    }

    /// <summary>Whether the arrangement is this game's own.</summary>
    public bool ThisGameOnly
    {
        get => _thisGameOnly;
        set
        {
            _thisGameOnly = value;
            if (!value) OptionStore.Set(_gameScope, LayoutKey, null);
            Keep();
        }
    }

    /// <summary>Makes the chosen control larger or smaller.</summary>
    public void Resize(float by)
    {
        if (_chosen < 0) return;
        var id = Id(_controls[_chosen]);
        var change = _changes.GetValueOrDefault(id, new(0, 0, 1));
        _changes[id] = change with { Size = Math.Clamp(change.Size + by, 0.6f, 2f) };
        _controls[_chosen] = Changed(_defaults[_chosen]);
        Keep();
        Invalidate();
    }

    /// <summary>Back to how it was: a game's own goes back to the console's, the console's to the app's.</summary>
    public void ResetLayout()
    {
        OptionStore.Set(_thisGameOnly ? _gameScope : _consoleScope, LayoutKey, null);
        Arrange(Width, Height);
        Invalidate();
    }

    private void Keep()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        OptionStore.Set(_thisGameOnly ? _gameScope : _consoleScope, LayoutKey,
            string.Join('|', _changes.Select(c => string.Create(culture, $"{c.Key}={c.Value.X},{c.Value.Y},{c.Value.Size}"))));
    }

    private void LoadChanges()
    {
        _changes.Clear();
        var own = OptionStore.Get(_gameScope, LayoutKey);
        _thisGameOnly = own is not null;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var part in (own ?? OptionStore.Get(_consoleScope, LayoutKey) ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.LastIndexOf('=');
            var n = part[(at + 1)..].Split(',');
            if (at > 0 && n.Length == 3 && float.TryParse(n[0], culture, out var x) && float.TryParse(n[1], culture, out var y)
                && float.TryParse(n[2], culture, out var size)) _changes[part[..at]] = new(x, y, size);
        }
    }

    private Control Changed(Control c) => _changes.TryGetValue(Id(c), out var change)
        ? c with
        {
            X = Math.Clamp(c.X + change.X * Width, 0, Width), Y = Math.Clamp(c.Y + change.Y * Height, 0, Height),
            Radius = c.Radius * change.Size, Wide = c.Wide * change.Size, Tall = c.Tall * change.Size,
        }
        : c;

    private void Edit(MotionEvent e)
    {
        var action = e.ActionMasked;
        if (action == MotionEventActions.Down)
        {
            float x = e.GetX(), y = e.GetY();
            float Away(int i) => MathF.Sqrt((x - _controls[i].X) * (x - _controls[i].X) + (y - _controls[i].Y) * (y - _controls[i].Y));
            var under = Enumerable.Range(0, _controls.Count)
                .Where(i => Near(_controls[i], x, y)).OrderBy(Away).DefaultIfEmpty(-1).First();
            _dragger = under < 0 ? -1 : e.GetPointerId(0);
            if (under >= 0) (_chosen, _grabX, _grabY) = (under, x - _controls[under].X, y - _controls[under].Y);
        }
        var finger = _dragger < 0 ? -1 : e.FindPointerIndex(_dragger);
        if (action == MotionEventActions.Move && finger >= 0)
        {
            var home = _defaults[_chosen];
            var id = Id(home);
            var x = Math.Clamp(e.GetX(finger) - _grabX, 0, Width);
            var y = Math.Clamp(e.GetY(finger) - _grabY, 0, Height);
            _changes[id] = _changes.GetValueOrDefault(id, new(0, 0, 1)) with { X = (x - home.X) / Width, Y = (y - home.Y) / Height };
            _controls[_chosen] = Changed(home);
        }
        if (action is MotionEventActions.Up or MotionEventActions.Cancel
            || action == MotionEventActions.PointerUp && e.GetPointerId(e.ActionIndex) == _dragger)
        {
            if (_dragger >= 0) Keep();
            _dragger = -1;
        }
        Invalidate();
    }

    // Nothing stays pressed under a pad that has gone, or is being rearranged.
    private void Release()
    {
        StopRewind(_holding);
        StopRewind(_wheel);
        _held.Clear();
        _down = 0;
        _state = default;
        _pads.Touch(default);
    }

    // ---- Rewind: its button held, or a finger turned about on the picture ----

    /// <summary>The game to rewind.</summary>
    public EmulationRunner? Runner { get; set; }

    private const float StartTurn = 35, StepTurn = 12; // degrees
    private int _holding = -1, _wheel = -1; // the fingers on the button and on the wheel
    private float _wheelX, _wheelY, _angle = float.NaN, _turned, _pending;
    private bool _turning;

    private bool CanRewind => Runner is { CanRewind: true };

    /// <summary>
    /// Set for consoles with a touch screen: where on the picture a point of this view is. With inside, null for a
    /// point beside the picture.
    /// </summary>
    public Func<float, float, bool, (short X, short Y)?>? PictureAt { get; set; }
    private int _touch = -1; // the finger on the console's touch screen
    private (short X, short Y) _touched;

    // Takes a finger that comes down on the picture and on no button.
    private bool StartTouch(int pointer, float x, float y)
    {
        if (PictureAt is null || _touch >= 0) return false;
        if (ShowsControls && _controls.Any(c => c.Kind is Kind.Stick or Kind.RightStick or Kind.Dpad
                ? (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y) < c.Radius * c.Radius * 2.6f : Near(c, x, y))) return false;
        if (PictureAt(x, y, true) is not { } at) return false;
        (_touch, _touched) = (pointer, at);
        Runner?.SetPointer(at.X, at.Y, true);
        return true;
    }

    private void StopTouch(int pointer)
    {
        if (pointer != _touch) return;
        _touch = -1;
        Runner?.SetPointer(_touched.X, _touched.Y, false);
    }

    // Takes the finger if it is one for rewinding.
    private bool StartRewind(int pointer, float x, float y)
    {
        if (!CanRewind) return false;
        if (ShowsControls && _holding < 0 && _controls.Any(c => c.Kind == Kind.Rewind && Near(c, x, y)))
        {
            _holding = pointer;
            Runner!.Rewinding = true;
            if (_settings.TouchHaptics) PerformHapticFeedback(FeedbackConstants.VirtualKey);
            return true;
        }
        // Only where nothing else is: a thumb rolling over the buttons is not turning the wheel.
        var free = !_shows || !_controls.Any(c => c.Kind is Kind.Button or Kind.Menu ? Near(c, x, y)
            : (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y) < c.Radius * c.Radius * 2.6f);
        if (_wheel >= 0 || !free) return false;
        (_wheel, _wheelX, _wheelY, _angle, _turned, _pending) = (pointer, x, y, float.NaN, 0, 0);
        return true;
    }

    private void Turn(float x, float y)
    {
        float dx = x - _wheelX, dy = y - _wheelY;
        // Too near where it started, the direction means nothing.
        if (MathF.Sqrt(dx * dx + dy * dy) < 30 * Resources!.DisplayMetrics!.Density) return;
        var angle = MathF.Atan2(dy, dx) * 180 / MathF.PI;
        var by = float.IsNaN(_angle) ? 0 : (angle - _angle + 540) % 360 - 180;
        _angle = angle;
        _turned += by;
        if (!_turning)
        {
            if (Math.Abs(_turned) < StartTurn) return;
            _turning = true;
            Runner!.Scrubbing = true;
            if (_settings.TouchHaptics) PerformHapticFeedback(FeedbackConstants.LongPress);
        }
        _pending += by;
        var steps = (int)(_pending / StepTurn);
        if (steps == 0) return;
        _pending -= steps * StepTurn;
        Runner!.Scrub(steps); // clockwise goes forward, the other way back
        if (_settings.TouchHaptics) PerformHapticFeedback(FeedbackConstants.ClockTick);
    }

    private void StopRewind(int pointer)
    {
        if (pointer == _holding)
        {
            _holding = -1;
            if (Runner is not null) Runner.Rewinding = false;
        }
        if (pointer == _wheel)
        {
            (_wheel, _turning) = (-1, false);
            if (Runner is not null) Runner.Scrubbing = false;
        }
    }

    // The wheel: most of a circle with an arrow at its end, going round with the finger.
    private void Wheel(Canvas canvas)
    {
        var density = Resources!.DisplayMetrics!.Density;
        var radius = 64 * density;
        // Kept on the screen when the finger came down near an edge.
        float x = Math.Clamp(_wheelX, radius * 1.3f, Math.Max(radius * 1.3f, Width - radius * 1.3f));
        float y = Math.Clamp(_wheelY, radius * 1.3f, Math.Max(radius * 1.3f, Height - radius * 1.3f));
        _fill.Color = Android.Graphics.Color.Argb(150, 0, 0, 0);
        canvas.DrawCircle(x, y, radius * 1.25f, _fill);
        _ring.StrokeWidth = density * 6;
        _ring.Alpha = 235;
        using var box = new RectF(x - radius, y - radius, x + radius, y + radius);
        canvas.DrawArc(box, _angle + 40, 280, false, _ring);
        // The head sits at the arc's start and points against the clock: the way back.
        var at = (_angle + 40) * MathF.PI / 180;
        float ex = x + radius * MathF.Cos(at), ey = y + radius * MathF.Sin(at), size = density * 14;
        float alongX = MathF.Sin(at), alongY = -MathF.Cos(at), outX = MathF.Cos(at), outY = MathF.Sin(at);
        using var head = new Android.Graphics.Path();
        head.MoveTo(ex + alongX * size, ey + alongY * size);
        head.LineTo(ex + outX * size * 0.8f, ey + outY * size * 0.8f);
        head.LineTo(ex - outX * size * 0.8f, ey - outY * size * 0.8f);
        head.Close();
        _fill.Color = Android.Graphics.Color.White;
        canvas.DrawPath(head, _fill);
        Twin(canvas, x, y, radius * 0.3f);
    }

    // Two triangles pointing back: not every font has the sign.
    private void Twin(Canvas canvas, float x, float y, float size)
    {
        using var path = new Android.Graphics.Path();
        foreach (var from in new[] { x - size, x })
        {
            path.MoveTo(from, y);
            path.LineTo(from + size, y - size * 0.7f);
            path.LineTo(from + size, y + size * 0.7f);
            path.Close();
        }
        _fill.Color = Android.Graphics.Color.Argb(235, 255, 255, 255);
        canvas.DrawPath(path, _fill);
    }

    private bool _shows = true;

    // With a real controller the screen stays clear: a touch brings the menu button up for a moment.
    private bool _peek;
    private Java.Lang.Runnable? _hidePeek;

    private bool MenuShown => _shows || _peek;

    private void Peek()
    {
        _hidePeek ??= new Java.Lang.Runnable(() => { _peek = false; Invalidate(); });
        RemoveCallbacks(_hidePeek);
        _peek = true;
        PostDelayed(_hidePeek, 3000);
        Invalidate();
    }

    /// <summary>Hidden while a real controller is connected, the menu button too.</summary>
    public bool ShowsControls
    {
        get => _shows;
        set
        {
            if (_shows == value) return;
            _shows = value;
            _peek = false;
            Release();
            Invalidate();
        }
    }

    public PadView(Context context, string system, string gameId, int controller, AppSettings settings, AndroidGamepads pads, Action menu) : base(context)
    {
        (_system, _gameScope) = (system, OptionStore.GameScope(gameId));
        (_settings, _pads, _menu) = (settings, pads, menu);
        Use(controller);
        _playStation = system.StartsWith("PlayStation") || system == "PSP";
        _ring.SetStyle(Paint.Style.Stroke);
        _ring.Color = Android.Graphics.Color.White;
        _text.TextAlign = Paint.Align.Center;
        if (Theme.Pixel) _text.SetTypeface(Typeface.CreateFromAsset(context.Assets, Theme.PixelFile));
        _text.Color = Android.Graphics.Color.White;
    }

    /// <summary>Shows the buttons of this kind of controller.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_design))]
    public void Use(int controller)
    {
        _design = PadDesign.For(_system, controller);
        // Each kind of Wii controller has its own arrangement.
        _consoleScope = "pad:" + _system + (_system == "Wii" ? ":" + controller : "");
        Release();
        Rebuild();
    }

    /// <summary>Applies a changed size or opacity.</summary>
    public void Rebuild()
    {
        Arrange(Width, Height);
        Invalidate();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        Arrange(w, h);
    }

    // DS and 3DS show two screens one above the other: the buttons draw closer together to leave them room.
    private static bool TwoScreens(string system) => system is "Nintendo DS" or "Nintendo 3DS";

    /// <summary>How much of an upright phone the picture gets; the buttons have the rest.</summary>
    public static float UprightShare(string system) => system switch { "Nintendo DS" => 0.66f, "Nintendo 3DS" => 0.63f, _ => 0.5f };

    // Two arrangements, upright and flat, in dp. Each side is one column: shoulders, then the d-pad or the action
    // buttons, then a stick towards the middle. The small buttons share one row at the bottom.
    private void Arrange(int width, int height)
    {
        _controls.Clear();
        _held.Clear();
        if (width == 0 || height == 0) return;
        var density = Resources!.DisplayMetrics!.Density;
        var upright = height > width;
        // Shrunk on small screens, where the chosen size would make the groups run into each other.
        var fits = upright ? Math.Min(width / (393f * density), height / (800f * density))
            : Math.Min(width / (800f * density), height / (390f * density));
        var u = density * Math.Min((float)_settings.TouchScale, fits * 1.1f) * (TwoScreens(_system) ? 0.78f : 1);
        float w = width / u, h = height / u;
        var sticks = _design.Stick;

        void Add(Kind kind, float x, float y, float radius) => _controls.Add(new(kind, x * u, y * u, radius * u));
        void Pill(PadButton b, float x, float y, float wide, float tall)
            => _controls.Add(new(Kind.Button, x * u, y * u, tall * u, b.Label, b.Button, Wide: wide * u, Tall: tall * u));

        var edge = upright ? 100f : 108f; // from a side to the middle of its group
        var main = upright ? h - (sticks ? 272 : 200) : sticks ? h * 0.44f : h - 140;
        var low = upright ? h - 130 : h - 72;
        var inward = upright ? 10f : 116f;

        // The console's own order: the stick comes first, except on PlayStation and PSP.
        var stickOnTop = sticks && !_playStation;
        if (!sticks) Add(Kind.Dpad, edge, main, 72);
        else if (stickOnTop)
        {
            Add(Kind.Stick, edge, main, 66);
            Add(Kind.Dpad, edge + inward, low, 50);
        }
        else
        {
            Add(Kind.Dpad, edge, main, 72);
            Add(Kind.Stick, edge + inward, low, 56);
        }
        if (_design.RightStick) Add(Kind.RightStick, w - edge - inward, low, 56);

        foreach (var b in _design.Face)
            _controls.Add(new(Kind.Button, (w - edge + b.X) * u, (main + b.Y) * u, b.Radius * u, b.Label, b.Button, b.Color, Face: true));

        // Two shoulders a side at the top; a third (the stick clicks) goes down with the small buttons.
        var top = upright ? Math.Max(h * UprightShare(_system) + 24, main - 130) : 36;
        for (var i = 0; i < Math.Min(2, _design.Left.Length); i++) Pill(_design.Left[i], 50 + i * 74, top, 33, 19);
        for (var i = 0; i < Math.Min(2, _design.Right.Length); i++) Pill(_design.Right[i], w - 50 - i * 74, top, 33, 19);

        var row = _design.Left.Skip(2).Concat(_design.Middle).Concat(_design.Right.Skip(2)).ToList();
        var bottom = upright ? h - (sticks ? 38 : 70) : h - 28;
        for (var i = 0; i < row.Count; i++) Pill(row[i], w / 2 + (i - (row.Count - 1) / 2f) * 68, bottom, 30, 16);

        Add(Kind.Menu, w / 2, upright ? top : 30, 18);
        Add(Kind.Rewind, w / 2 + 52, upright ? top : 30, 18);

        _defaults.Clear();
        _defaults.AddRange(_controls);
        _chosen = _dragger = -1;
        LoadChanges();
        for (var i = 0; i < _controls.Count; i++) _controls[i] = Changed(_defaults[i]);
    }

    protected override void OnDraw(Canvas canvas)
    {
        var alpha = (float)_settings.TouchOpacity;
        foreach (var c in _controls)
        {
            if (!_editing && (c.Kind == Kind.Menu ? !MenuShown : !ShowsControls)) continue;
            if (c.Kind == Kind.Rewind && !CanRewind) continue;
            switch (c.Kind)
            {
                case Kind.Dpad:
                    Cross(canvas, c, alpha);
                    break;
                case Kind.Stick:
                    Knob(canvas, c, _state.LeftX, _state.LeftY, alpha);
                    break;
                case Kind.RightStick:
                    Knob(canvas, c, _state.RightX, _state.RightY, alpha);
                    break;
                case Kind.Rewind:
                    Button(canvas, c, _holding >= 0, alpha);
                    break;
                default:
                    Button(canvas, c, c.Kind == Kind.Button && (_down & 1 << (int)c.Button) != 0, alpha);
                    break;
            }
        }
        if (_editing && _chosen >= 0) Outline(canvas, _controls[_chosen]);
        if (_turning) Wheel(canvas);
    }

    private void Outline(Canvas canvas, Control c)
    {
        var gap = Resources!.DisplayMetrics!.Density * 6;
        var (wide, tall) = c.Wide > 0 ? (c.Wide, c.Tall) : (c.Radius, c.Radius);
        _ring.Color = Android.Graphics.Color.ParseColor(Theme.Current.Accent);
        _ring.StrokeWidth = gap / 2;
        using var box = new RectF(c.X - wide - gap, c.Y - tall - gap, c.X + wide + gap, c.Y + tall + gap);
        canvas.DrawRoundRect(box, gap * 2, gap * 2, _ring);
        _ring.Color = Android.Graphics.Color.White;
    }

    private void Button(Canvas canvas, Control c, bool pressed, float alpha)
    {
        // Action buttons have pictures; every other button is drawn here, so that they all match.
        var name = c.Wide > 0 || c.Kind is Kind.Menu or Kind.Rewind ? null : c.Label switch
        {
            "A" or "B" or "C" or "D" or "X" or "Y" or "Z" or "1" or "2" or "I" or "II" => c.Label,
            "✕" => "cross", "○" => "circle", "□" => "square", "△" => "triangle",
            "C▲" => "c_up", "C▼" => "c_down", "C◀" => "c_left", "C▶" => "c_right",
            "FIRE" => "atari-fire",
            _ => null,
        };
        // The body carries the console's colour.
        var body = Android.Graphics.Color.ParseColor(pressed ? Theme.Current.Accent : c.Color ?? "#000000");
        _fill.Color = Android.Graphics.Color.Argb((int)((pressed ? 230 : c.Color is null ? 80 : 170) * alpha), body.R, body.G, body.B);
        _ring.StrokeWidth = Resources!.DisplayMetrics!.Density * 1.6f;
        _ring.Alpha = (int)(230 * alpha);

        if (c.Wide > 0)
        {
            using var box = new RectF(c.X - c.Wide, c.Y - c.Tall, c.X + c.Wide, c.Y + c.Tall);
            canvas.DrawRoundRect(box, c.Tall, c.Tall, _fill);
            canvas.DrawRoundRect(box, c.Tall, c.Tall, _ring);
            Write(canvas, c.Label, c.X, c.Y, c.Tall * (c.Label.Length > 3 ? 0.68f : 0.9f), alpha);
            return;
        }

        canvas.DrawCircle(c.X, c.Y, c.Radius, _fill);
        // Drawn as three lines: not every font has the sign for a menu.
        if (c.Kind == Kind.Menu)
        {
            canvas.DrawCircle(c.X, c.Y, c.Radius, _ring);
            for (var line = -1; line <= 1; line++)
                canvas.DrawLine(c.X - c.Radius * 0.45f, c.Y + line * c.Radius * 0.3f, c.X + c.Radius * 0.45f,
                    c.Y + line * c.Radius * 0.3f, _ring);
            return;
        }
        if (c.Kind == Kind.Rewind)
        {
            canvas.DrawCircle(c.X, c.Y, c.Radius, _ring);
            Twin(canvas, c.X, c.Y, c.Radius * 0.55f);
            return;
        }
        // The pictures keep an empty margin around the button, so they are drawn larger than it.
        if (name is not null && Picture(name) is { } picture)
            Stamp(canvas, picture, c.X, c.Y, c.Radius * 1.18f, c.Radius * 1.18f, alpha);
        else
        {
            canvas.DrawCircle(c.X, c.Y, c.Radius, _ring);
            Write(canvas, c.Label, c.X, c.Y, c.Radius * (c.Label.Length > 2 ? 0.48f : 0.8f), alpha);
        }
    }

    // Four separate arms, so that each lights up by itself. An arm's drawing is 52 by 60 inside 74 by 86.
    private void Cross(Canvas canvas, Control c, float alpha)
    {
        var k = c.Radius / 86;
        foreach (var (button, side, dx, dy) in new[]
        {
            (GameButton.Up, "up", 0, -1), (GameButton.Down, "down", 0, 1),
            (GameButton.Left, "left", -1, 0), (GameButton.Right, "right", 1, 0),
        })
        {
            float x = c.X + dx * 56 * k, y = c.Y + dy * 56 * k;
            var down = _state.IsDown(button);
            if (down)
            {
                var accent = Android.Graphics.Color.ParseColor(Theme.Current.Accent);
                _fill.Color = Android.Graphics.Color.Argb((int)(230 * alpha), accent.R, accent.G, accent.B);
                canvas.DrawCircle(x, y, 26 * k, _fill);
            }
            // Left and right are the same drawing turned: wider than tall.
            float halfWidth = (dx == 0 ? 37 : 43) * k, halfHeight = (dx == 0 ? 43 : 37) * k;
            if (Picture($"dpad-{side}{(_playStation ? "_psx" : "")}") is { } arm)
                Stamp(canvas, arm, x, y, halfWidth, halfHeight, alpha);
        }
    }

    private void Knob(Canvas canvas, Control c, short x, short y, float alpha)
    {
        if (Picture("thumbstick-background") is { } ring) Stamp(canvas, ring, c.X, c.Y, c.Radius * 1.05f, c.Radius * 1.05f, alpha);
        var travel = c.Radius * 0.55f / short.MaxValue;
        if (Picture("thumbstick-pad") is { } pad)
            Stamp(canvas, pad, c.X + x * travel, c.Y + y * travel, c.Radius * 0.55f, c.Radius * 0.55f, alpha);
    }

    private Bitmap? Picture(string name)
    {
        if (_pictures.TryGetValue(name, out var picture)) return picture;
        try
        {
            using var stream = Context!.Assets!.Open($"Pad/{name}.png");
            picture = BitmapFactory.DecodeStream(stream);
        }
        catch (Java.IO.IOException) { picture = null; } // drawn instead
        return _pictures[name] = picture;
    }

    private void Stamp(Canvas canvas, Bitmap picture, float x, float y, float halfWidth, float halfHeight, float alpha)
    {
        _image.Alpha = (int)(255 * alpha);
        using var target = new RectF(x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight);
        canvas.DrawBitmap(picture, null, target, _image);
    }

    private void Write(Canvas canvas, string label, float x, float y, float size, float alpha)
    {
        _text.TextSize = Theme.Pixel ? size * Theme.PixelScale : size;
        _text.Alpha = (int)(255 * alpha);
        canvas.DrawText(label, x, y + size * 0.36f, _text);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        if (_editing) { Edit(e); return true; }
        var action = e.ActionMasked;
        var lifted = action is MotionEventActions.Up or MotionEventActions.PointerUp ? e.ActionIndex : -1;

        if (action is MotionEventActions.Down or MotionEventActions.PointerDown && MenuShown
            && _controls.Any(c => c.Kind == Kind.Menu && Near(c, e.GetX(e.ActionIndex), e.GetY(e.ActionIndex))))
        {
            _menu();
            return true;
        }
        // Any touch, a swipe in from the edge for the navigation bar included.
        if (!_shows && action is MotionEventActions.Down) Peek();

        if (action is MotionEventActions.Down or MotionEventActions.Cancel)
        {
            _held.Clear();
            StopRewind(_holding);
            StopRewind(_wheel);
            StopTouch(_touch);
        }
        if (lifted >= 0)
        {
            _held.Remove(e.GetPointerId(lifted));
            StopRewind(e.GetPointerId(lifted));
            StopTouch(e.GetPointerId(lifted));
        }
        else if (action is MotionEventActions.Down or MotionEventActions.PointerDown
            && !StartTouch(e.GetPointerId(e.ActionIndex), e.GetX(e.ActionIndex), e.GetY(e.ActionIndex))
            && !StartRewind(e.GetPointerId(e.ActionIndex), e.GetX(e.ActionIndex), e.GetY(e.ActionIndex)) && ShowsControls)
            Grab(e.GetPointerId(e.ActionIndex), e.GetX(e.ActionIndex), e.GetY(e.ActionIndex));
        if (action == MotionEventActions.Move && _wheel >= 0 && e.FindPointerIndex(_wheel) is var turner and >= 0)
            Turn(e.GetX(turner), e.GetY(turner));

        if (action == MotionEventActions.Move && _touch >= 0 && e.FindPointerIndex(_touch) is var finger and >= 0
            && PictureAt?.Invoke(e.GetX(finger), e.GetY(finger), false) is { } moved)
        {
            _touched = moved;
            Runner?.SetPointer(moved.X, moved.Y, true);
        }

        var buttons = 0;
        short lx = 0, ly = 0, rx = 0, ry = 0;
        if (action != MotionEventActions.Cancel && ShowsControls)
            for (var i = 0; i < e.PointerCount; i++)
            {
                if (i == lifted || e.GetPointerId(i) == _holding || e.GetPointerId(i) == _wheel || e.GetPointerId(i) == _touch) continue;
                float x = e.GetX(i), y = e.GetY(i);
                if (!_held.TryGetValue(e.GetPointerId(i), out var held))
                {
                    foreach (var c in _controls)
                        if (c.Kind == Kind.Button && Near(c, x, y)) buttons |= 1 << (int)c.Button;
                    buttons |= Between(x, y);
                    continue;
                }

                float dx = (x - held.X) / held.Radius, dy = (y - held.Y) / held.Radius;
                var distance = MathF.Sqrt(dx * dx + dy * dy);
                var reach = distance > 1 ? 1 / distance : 1;
                switch (held.Kind)
                {
                    // Eight ways: a direction counts within 67.5 degrees, so corners press two.
                    case Kind.Dpad when distance > 0.2f:
                        if (dx / distance > 0.38f) buttons |= 1 << (int)GameButton.Right;
                        if (dx / distance < -0.38f) buttons |= 1 << (int)GameButton.Left;
                        if (dy / distance > 0.38f) buttons |= 1 << (int)GameButton.Down;
                        if (dy / distance < -0.38f) buttons |= 1 << (int)GameButton.Up;
                        break;
                    case Kind.Stick:
                        lx = (short)(dx * reach * short.MaxValue);
                        ly = (short)(dy * reach * short.MaxValue);
                        break;
                    case Kind.RightStick:
                        rx = (short)(dx * reach * short.MaxValue);
                        ry = (short)(dy * reach * short.MaxValue);
                        break;
                }
            }

        // The C buttons are not joypad buttons: they push the right stick.
        bool Held(GameButton b) => (buttons & 1 << (int)b) != 0;
        if (Held(GameButton.RightStickUp)) ry = -short.MaxValue;
        if (Held(GameButton.RightStickDown)) ry = short.MaxValue;
        if (Held(GameButton.RightStickLeft)) rx = -short.MaxValue;
        if (Held(GameButton.RightStickRight)) rx = short.MaxValue;

        var state = new PadState(buttons & 0xFFFF, lx, ly, rx, ry);
        if (_settings.TouchHaptics && (buttons & ~_down) != 0)
            PerformHapticFeedback(FeedbackConstants.VirtualKey);
        _down = buttons;
        _state = state;
        _pads.Touch(state);
        Invalidate();
        return true;
    }

    // A finger that comes down on a stick or d-pad takes it. A button under the finger comes first.
    private void Grab(int pointer, float x, float y)
    {
        if (_controls.Any(c => c.Kind == Kind.Button && Near(c, x, y))) return;
        float Away(Control c) => MathF.Sqrt((x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y)) / c.Radius;
        var touched = _controls
            .Where(c => Away(c) < c.Kind switch { Kind.Stick => 1.6f, Kind.RightStick => 1.4f, Kind.Dpad => 1.35f, _ => 0 })
            .MinBy(Away);
        if (touched is not null) _held[pointer] = touched;
    }

    // A thumb laid between two neighbouring action buttons presses both (run and jump), as on a real pad.
    private int Between(float x, float y)
    {
        var buttons = 0;
        for (var i = 0; i < _controls.Count; i++)
            for (var j = i + 1; j < _controls.Count; j++)
            {
                Control a = _controls[i], b = _controls[j];
                if (!a.Face || !b.Face) continue;
                var size = Math.Min(a.Radius, b.Radius);
                // Buttons across from each other are not neighbours.
                if (MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) > size * 3) continue;
                float dx = x - (a.X + b.X) / 2, dy = y - (a.Y + b.Y) / 2;
                if (dx * dx + dy * dy <= size * size * 0.36f) buttons |= 1 << (int)a.Button | 1 << (int)b.Button;
            }
        return buttons;
    }

    // A little larger than drawn: thumbs are not precise.
    private static bool Near(Control c, float x, float y)
        => c.Wide > 0 ? Math.Abs(x - c.X) <= c.Wide * 1.08f && Math.Abs(y - c.Y) <= c.Tall * 1.3f
            : (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y) <= c.Radius * c.Radius * 1.45f;
}
