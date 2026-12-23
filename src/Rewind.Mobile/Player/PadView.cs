using Android.Content;
using Android.Graphics;
using Android.Views;
using Paint = Android.Graphics.Paint;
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
    private enum Kind { Button, Dpad, Stick, RightStick, Menu }

    private sealed record Control(Kind Kind, float X, float Y, float Radius, string Label = "", GameButton Button = default, string? Color = null);

    private readonly PadDesign _design;
    private readonly AppSettings _settings;
    private readonly AndroidGamepads _pads;
    private readonly Action _menu;
    private readonly Paint _fill = new(PaintFlags.AntiAlias);
    private readonly Paint _text = new(PaintFlags.AntiAlias);
    private readonly List<Control> _controls = new();
    private PadState _state;
    private int _down; // as touched, C buttons included

    /// <summary>Hidden while a real controller is connected; the menu button stays.</summary>
    public bool ShowsControls { get; set; } = true;

    public PadView(Context context, string system, AppSettings settings, AndroidGamepads pads, Action menu) : base(context)
    {
        (_design, _settings, _pads, _menu) = (PadDesign.For(system), settings, pads, menu);
        _text.TextAlign = Paint.Align.Center;
        _text.Color = Android.Graphics.Color.White;
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        Arrange(w, h);
    }

    // Two arrangements, upright and flat, measured in dp from the edges.
    private void Arrange(int width, int height)
    {
        _controls.Clear();
        var u = Resources!.DisplayMetrics!.Density * (float)_settings.TouchScale;
        var upright = height > width;
        var centre = height - (upright ? 190 : 125) * u;
        float left = 92 * u, right = width - 92 * u;

        _controls.Add(new(_design.Stick ? Kind.Stick : Kind.Dpad, left, centre, 76 * u));
        // A console with a stick has a d-pad too: smaller, above it when upright, beside it when flat.
        if (_design.Stick)
            _controls.Add(upright ? new(Kind.Dpad, left + 45 * u, centre - 122 * u, 44 * u)
                : new(Kind.Dpad, left + 150 * u, height - 62 * u, 48 * u));
        if (_design.RightStick)
            _controls.Add(upright ? new(Kind.RightStick, right - 45 * u, centre - 122 * u, 44 * u)
                : new(Kind.RightStick, right - 150 * u, height - 62 * u, 48 * u));
        foreach (var b in _design.Face)
            _controls.Add(new(Kind.Button, right + b.X * u, centre + b.Y * u, b.Radius * u, b.Label, b.Button, b.Color));

        var shoulders = centre - (_design.Stick && upright ? 205 : 128) * u;
        for (var i = 0; i < _design.Left.Length; i++)
            _controls.Add(new(Kind.Button, (44 + i * 62) * u, shoulders, 27 * u, _design.Left[i].Label, _design.Left[i].Button));
        for (var i = 0; i < _design.Right.Length; i++)
            _controls.Add(new(Kind.Button, width - (44 + i * 62) * u, shoulders, 27 * u, _design.Right[i].Label, _design.Right[i].Button));

        var count = _design.Middle.Length;
        for (var i = 0; i < count; i++)
            _controls.Add(new(Kind.Button, width / 2f + (i - (count - 1) / 2f) * 62 * u, height - 38 * u, 25 * u,
                _design.Middle[i].Label, _design.Middle[i].Button));

        _controls.Add(new(Kind.Menu, width / 2f, upright ? height - 92 * u : 30 * u, 22 * u, "☰"));
    }

    protected override void OnDraw(Canvas canvas)
    {
        var alpha = (float)_settings.TouchOpacity;
        foreach (var c in _controls)
        {
            if (!ShowsControls && c.Kind != Kind.Menu) continue;
            Disc(canvas, c.X, c.Y, c.Radius, c.Kind == Kind.Button && (_down & 1 << (int)c.Button) != 0, alpha, c.Color);

            if (c.Kind == Kind.Dpad)
            {
                foreach (var (button, label, dx, dy) in new[]
                {
                    (GameButton.Up, "▲", 0f, -0.62f), (GameButton.Down, "▼", 0f, 0.62f),
                    (GameButton.Left, "◀", -0.62f, 0f), (GameButton.Right, "▶", 0.62f, 0f),
                })
                {
                    float x = c.X + dx * c.Radius, y = c.Y + dy * c.Radius;
                    Disc(canvas, x, y, c.Radius * 0.27f, _state.IsDown(button), alpha);
                    Write(canvas, label, x, y, c.Radius * 0.24f, alpha);
                }
            }
            else if (c.Kind == Kind.Stick)
            {
                var travel = c.Radius * 0.55f / short.MaxValue;
                Disc(canvas, c.X + _state.LeftX * travel, c.Y + _state.LeftY * travel, c.Radius * 0.45f, true, alpha);
            }
            else if (c.Kind == Kind.RightStick)
            {
                var travel = c.Radius * 0.55f / short.MaxValue;
                Disc(canvas, c.X + _state.RightX * travel, c.Y + _state.RightY * travel, c.Radius * 0.45f, true, alpha);
            }
            else Write(canvas, c.Label, c.X, c.Y, c.Radius * (c.Label.Length > 2 ? 0.5f : 0.8f), alpha);
        }
    }

    private void Disc(Canvas canvas, float x, float y, float radius, bool down, float alpha, string? color = null)
    {
        var paint = Android.Graphics.Color.ParseColor(down ? "#5B8CFF" : color ?? "#FFFFFF");
        var strength = down ? 255 : color is null ? 90 : 190;
        _fill.Color = Android.Graphics.Color.Argb((int)(strength * alpha), paint.R, paint.G, paint.B);
        canvas.DrawCircle(x, y, radius, _fill);
    }

    private void Write(Canvas canvas, string label, float x, float y, float size, float alpha)
    {
        _text.TextSize = size;
        _text.Alpha = (int)(255 * alpha);
        canvas.DrawText(label, x, y + size * 0.36f, _text);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null) return false;
        var action = e.ActionMasked;
        var lifted = action is MotionEventActions.Up or MotionEventActions.PointerUp ? e.ActionIndex : -1;

        if (action is MotionEventActions.Down or MotionEventActions.PointerDown
            && _controls.Any(c => c.Kind == Kind.Menu && Near(c, e.GetX(e.ActionIndex), e.GetY(e.ActionIndex))))
        {
            _menu();
            return true;
        }

        var buttons = 0;
        short lx = 0, ly = 0, rx = 0, ry = 0;
        if (action != MotionEventActions.Cancel && ShowsControls)
            for (var i = 0; i < e.PointerCount; i++)
            {
                if (i == lifted) continue;
                float x = e.GetX(i), y = e.GetY(i);
                foreach (var c in _controls)
                {
                    float dx = (x - c.X) / c.Radius, dy = (y - c.Y) / c.Radius;
                    var distance = MathF.Sqrt(dx * dx + dy * dy);
                    switch (c.Kind)
                    {
                        // Eight ways: a direction counts within 67.5 degrees, so corners press two.
                        case Kind.Dpad when distance is > 0.2f and < 1.35f:
                            if (dx / distance > 0.38f) buttons |= 1 << (int)GameButton.Right;
                            if (dx / distance < -0.38f) buttons |= 1 << (int)GameButton.Left;
                            if (dy / distance > 0.38f) buttons |= 1 << (int)GameButton.Down;
                            if (dy / distance < -0.38f) buttons |= 1 << (int)GameButton.Up;
                            break;
                        case Kind.Stick when distance < 1.6f:
                            var reach = distance > 1 ? 1 / distance : 1;
                            lx = (short)(dx * reach * short.MaxValue);
                            ly = (short)(dy * reach * short.MaxValue);
                            break;
                        case Kind.RightStick when distance < 1.4f:
                            var limit = distance > 1 ? 1 / distance : 1;
                            rx = (short)(dx * limit * short.MaxValue);
                            ry = (short)(dy * limit * short.MaxValue);
                            break;
                        case Kind.Button when Near(c, x, y):
                            buttons |= 1 << (int)c.Button;
                            break;
                    }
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

    // A little larger than drawn: thumbs are not precise.
    private static bool Near(Control c, float x, float y)
        => (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y) <= c.Radius * c.Radius * 1.45f;
}
