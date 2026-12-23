using Android.Content;
using Android.Graphics;
using Android.Views;
using Paint = Android.Graphics.Paint;
using View = Android.Views.View;
using RectF = Android.Graphics.RectF;
using Rewind.Core.Emulation;
using Rewind.Core.Services;

namespace Rewind.Mobile.Player;

/// <summary>The game's picture: at the top when the phone is upright, in the middle when it lies flat.</summary>
public sealed class GameView : View
{
    private readonly Paint _paint = new();
    private readonly string _scaling;
    private volatile PixelFrame? _frame;
    private PixelFrame? _drawn;
    private Bitmap? _bitmap;

    public GameView(Context context, AppSettings settings) : base(context)
    {
        _scaling = settings.Scaling;
        _paint.FilterBitmap = settings.Filter == "Smooth";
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
    public void Show(PixelFrame frame)
    {
        _frame = frame;
        PostInvalidate();
    }

    protected override void OnDraw(Canvas canvas)
    {
        canvas.DrawColor(Android.Graphics.Color.Black);
        if (_frame is not { } frame) return;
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

        var upright = Height > Width;
        float areaWidth = Width, areaHeight = upright ? Height * 0.5f : Height;
        var scale = Math.Min(areaWidth / frame.Width, areaHeight / frame.Height);
        if (_scaling == "Integer scale") scale = Math.Max(1, MathF.Floor(scale));
        if (_scaling == "Original size") scale = 1;
        float width = frame.Width * scale, height = frame.Height * scale;
        if (_scaling == "Stretch") (width, height) = (areaWidth, areaHeight);
        float x = (areaWidth - width) / 2, y = (areaHeight - height) / 2;
        using var target = new RectF(x, y, x + width, y + height);
        canvas.DrawBitmap(_bitmap, null, target, _paint);
    }
}
