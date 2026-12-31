using Android.Content;
using Android.Graphics;
using Android.Views;
using Paint = Android.Graphics.Paint;
using View = Android.Views.View;
using RectF = Android.Graphics.RectF;
using Rewind.Core.Emulation;

namespace Rewind.Mobile.Player;

/// <summary>The game's picture: at the top when the phone is upright, in the middle when it lies flat.</summary>
public sealed class GameView : View
{
    private readonly Paint _paint = new();
    private string _scaling;
    private string _filter = "";
    private volatile PixelFrame? _frame;
    private PixelFrame? _drawn;
    private Bitmap? _bitmap;

    public string Scaling
    {
        get => _scaling;
        set { _scaling = value; PostInvalidate(); }
    }

    /// <summary>How much of the height the picture gets on an upright phone.</summary>
    public float UprightShare { get; set; } = 0.5f;

    public string Filter
    {
        get => _filter;
        set { _filter = value; _paint.FilterBitmap = value == "Smooth"; PostInvalidate(); }
    }

    public GameView(Context context, string scaling, string filter) : base(context)
    {
        _scaling = scaling;
        Filter = filter;
        // The frames are BGRA and Android reads RGBA: swap red and blue while drawing.
        _paint.SetColorFilter(new ColorMatrixColorFilter(new float[]
        {
            0, 0, 1, 0, 0,
            0, 1, 0, 0, 0,
            1, 0, 0, 0, 0,
            0, 0, 0, 1, 0,
        }));
    }

    /// <summary>Called on the emulation thread.</summary>
    /// <summary>The game draws on the window behind: this view only shows copies, over it.</summary>
    public bool Direct { get; set; }

    public void Show(PixelFrame? frame)
    {
        _frame = frame;
        PostInvalidate();
    }

    /// <summary>Where the picture goes on a screen of this size.</summary>
    public RectF Target(int viewWidth, int viewHeight, int frameWidth, int frameHeight, double aspect = 0)
    {
        if (aspect > 0) frameWidth = (int)Math.Round(frameHeight * aspect);
        var upright = viewHeight > viewWidth;
        float areaWidth = viewWidth, areaHeight = upright ? viewHeight * UprightShare : viewHeight;
        var scale = Math.Min(areaWidth / frameWidth, areaHeight / frameHeight);
        if (_scaling == "Integer scale") scale = Math.Max(1, MathF.Floor(scale));
        if (_scaling == "Original size") scale = 1;
        float width = frameWidth * scale, height = frameHeight * scale;
        if (_scaling == "Stretch") (width, height) = (areaWidth, areaHeight);
        float x = (areaWidth - width) / 2, y = (areaHeight - height) / 2;
        return new RectF(x, y, x + width, y + height);
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (_frame is not { } frame)
        {
            if (!Direct) canvas.DrawColor(Android.Graphics.Color.Black);
            return;
        }
        canvas.DrawColor(Android.Graphics.Color.Black);
        if (_bitmap is null || _bitmap.Width != frame.Width || _bitmap.Height != frame.Height)
        {
            _bitmap?.Recycle();
            _bitmap = Bitmap.CreateBitmap(frame.Width, frame.Height, Bitmap.Config.Argb8888!)!;
            _drawn = null;
        }
        if (!ReferenceEquals(_drawn, frame))
        {
            using var pixels = Java.Nio.ByteBuffer.Wrap(frame.Bgra)!;
            _bitmap.CopyPixelsFromBuffer(pixels);
            _drawn = frame;
        }

        using var target = Target(Width, Height, frame.Width, frame.Height, frame.Aspect);
        canvas.DrawBitmap(_bitmap, null, target, _paint);
    }
}
