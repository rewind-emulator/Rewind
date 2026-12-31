using Rewind.Core.Services;
using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Button = Android.Widget.Button;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using View = Android.Views.View;

namespace Rewind.Mobile.Player;

/// <summary>The small bar over the game while the touch buttons are being moved about.</summary>
public sealed class PadEditor : LinearLayout
{
    private readonly PadView _pad;
    private readonly Button _scope;
    private readonly string _system;
    private readonly float _dp;
    private Action? _done;

    public bool IsOpen => Visibility == ViewStates.Visible;

    public PadEditor(Context context, PadView pad, string system) : base(context)
    {
        (_pad, _system) = (pad, system);
        _dp = context.Resources!.DisplayMetrics!.Density;
        Orientation = Orientation.Vertical;
        Visibility = ViewStates.Gone;
        SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
        Background = Rounded(Color.ParseColor(Theme.Current.Raised), 18);

        var hint = new TextView(context) { Text = L.T("Drag a button to move it. − and + resize the chosen one."), TextSize = 12, Gravity = GravityFlags.Center };
        hint.SetTextColor(Color.ParseColor(Theme.Current.Muted));
        AddView(hint);
        var row = new LinearLayout(context);
        void Add(string label, Action action, float weight)
        {
            var size = new LayoutParams(0, Dp(42), weight);
            size.SetMargins(Dp(3), Dp(6), Dp(3), 0);
            row.AddView(Make(label, action), size);
        }
        Add("−", () => _pad.Resize(-0.1f), 1);
        Add("+", () => _pad.Resize(0.1f), 1);
        Add(L.T("Reset"), () => { _pad.ResetLayout(); Name(); }, 1.3f);
        Add(L.T("Done"), Finish, 1.3f);
        AddView(row);
        _scope = Make("", () => { _pad.ThisGameOnly = !_pad.ThisGameOnly; Name(); });
        var under = new LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42));
        under.SetMargins(Dp(3), Dp(6), Dp(3), 0);
        AddView(_scope, under);
    }

    public void Open(Action done)
    {
        _done = done;
        _pad.Editing = true;
        Name();
        // Out of the buttons' way: over the picture, which is the upper half of an upright screen.
        var screen = Resources!.DisplayMetrics!;
        var upright = screen.HeightPixels > screen.WidthPixels;
        var at = new FrameLayout.LayoutParams(Math.Min(Dp(340), screen.WidthPixels - Dp(24)), ViewGroup.LayoutParams.WrapContent,
            upright ? GravityFlags.Top | GravityFlags.CenterHorizontal : GravityFlags.Center);
        if (upright) at.TopMargin = (int)(screen.HeightPixels * 0.14);
        LayoutParameters = at;
        Visibility = ViewStates.Visible;
    }

    public void Finish()
    {
        if (!IsOpen) return;
        Visibility = ViewStates.Gone;
        _pad.Editing = false;
        _done?.Invoke();
    }

    private void Name() => _scope.Text = _pad.ThisGameOnly ? L.T("Used for: this game only") : L.F("Used for: every {0} game", _system);

    private Button Make(string text, Action action)
    {
        var button = new Button(Context) { Text = text };
        button.SetAllCaps(false);
        button.SetTextColor(Color.ParseColor(Theme.Current.Text));
        button.SetPadding(0, 0, 0, 0);
        button.Background = Rounded(Color.ParseColor(Theme.Current.Button), 12);
        button.StateListAnimator = null;
        button.Click += (_, _) => action();
        return button;
    }

    private GradientDrawable Rounded(Color color, int radius)
    {
        var shape = new GradientDrawable();
        shape.SetColor(color);
        shape.SetCornerRadius(Dp(radius));
        return shape;
    }

    private int Dp(int value) => (int)(value * _dp);
}
