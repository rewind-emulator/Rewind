using Android.Graphics;
using View = Android.Views.View;

namespace Rewind.Mobile;

/// <summary>Frosted glass: blurs what is behind a sheet or menu. Android 12 and later; older ones only dim.</summary>
public static class Blur
{
    public static bool Supported => OperatingSystem.IsAndroidVersionAtLeast(31);

    /// <param name="radius">In dp; zero makes the view sharp again.</param>
    public static void Set(View? view, float radius)
    {
        if (view is null || !OperatingSystem.IsAndroidVersionAtLeast(31)) return;
        var pixels = radius * view.Resources!.DisplayMetrics!.Density;
        view.SetRenderEffect(pixels > 0 ? RenderEffect.CreateBlurEffect(pixels, pixels, Shader.TileMode.Clamp!) : null);
    }
}
