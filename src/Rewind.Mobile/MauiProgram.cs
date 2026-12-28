using Microsoft.Maui.Handlers;

namespace Rewind.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>().ConfigureFonts(fonts =>
        {
            fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
            fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            fonts.AddFont(Theme.PixelFile, "Pixel");
        });
        // Runs after the usual font mapping: in the pixel theme the same sizes would not fit.
        LabelHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, _) => Shrink(handler.PlatformView));
        ButtonHandler.Mapper.AppendToMapping(nameof(ITextStyle.Font), (handler, _) => Shrink(handler.PlatformView));
        return builder.Build();
    }

    private static void Shrink(Android.Widget.TextView text)
    {
        if (Theme.Pixel) text.SetTextSize(Android.Util.ComplexUnitType.Px, text.TextSize * Theme.PixelScale);
    }
}
