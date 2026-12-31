using Rewind.Core.Services;

namespace Rewind.Mobile;

public sealed record Palette(string Name, string Surface, string Raised, string Button, string Accent, string Text, string Muted,
    string Bar, string Selected, bool Dark);

/// <summary>The colours of the app. The chosen theme's name is in the shared settings.</summary>
public static class Theme
{
    public static readonly Palette[] All =
    {
        new("Midnight", "#14161C", "#1E212A", "#2A2E3A", "#5B8CFF", "#FFFFFF", "#8A91A5", "#1A1D25", "#2C3A5C", true),
        new("AMOLED", "#000000", "#0E0E10", "#1C1C20", "#3D7DFF", "#F2F2F2", "#7E7E86", "#000000", "#14213D", true),
        new("Daylight", "#F6F7FB", "#FFFFFF", "#E4E8F2", "#2F6BFF", "#1B1F2A", "#667085", "#FFFFFF", "#DCE6FF", false),
        new("Game Boy", "#C4D96B", "#B3CB4E", "#9BBC0F", "#306230", "#0F380F", "#3F5F1F", "#B3CB4E", "#9BBC0F", false),
        new("Synthwave", "#1A0B2E", "#2D1250", "#40196E", "#FF3CAC", "#F4E9FF", "#A78BC9", "#230F40", "#4B1D6B", true),
    };

    public static Palette Current { get; private set; } = All[0];

    /// <summary>The Game Boy theme writes in pixel letters.</summary>
    public static bool Pixel => Current.Name == "Game Boy";
    public const string PixelFile = "PressStart2P-Regular.ttf";
    public static string Font => Pixel ? "Pixel" : "OpenSansRegular";
    public static string Bold => Pixel ? "Pixel" : "OpenSansSemibold";
    // Pixel letters are much wider than others of the same size.
    public const float PixelScale = 0.7f;

    public static Color Surface => Color.FromArgb(Current.Surface);
    public static Color Raised => Color.FromArgb(Current.Raised);
    public static Color Button => Color.FromArgb(Current.Button);
    public static Color Accent => Color.FromArgb(Current.Accent);
    public static Color Text => Color.FromArgb(Current.Text);
    public static Color Muted => Color.FromArgb(Current.Muted);
    public static Color Bar => Color.FromArgb(Current.Bar);
    public static Color Selected => Color.FromArgb(Current.Selected);

    public static void Use(Application app, AppSettings settings)
    {
        Current = All.FirstOrDefault(p => p.Name == settings.ThemeName) ?? All[0];
        app.UserAppTheme = Current.Dark ? AppTheme.Dark : AppTheme.Light;
        app.Resources["Surface"] = Surface;
        app.Resources["Raised"] = Raised;
        app.Resources["Accent"] = Accent;
        app.Resources["Text"] = Text;
        app.Resources["Muted"] = Muted;
        app.Resources["Font"] = Font;
        app.Resources["Bold"] = Bold;
    }

    public static Microsoft.Maui.Controls.Button MakeButton(string text, bool primary = false) => new()
    {
        Text = L.T(text), CornerRadius = 12, FontFamily = Font,
        BackgroundColor = primary ? Accent : Button, TextColor = primary ? Colors.White : Text,
    };
}
