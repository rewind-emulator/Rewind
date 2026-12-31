using System.Text.Json;

namespace Rewind.Core.Services;

/// <summary>
/// The app's words in the user's language. The English text is the key: what a language file does not have is
/// shown in English. The files are Lang/&lt;code&gt;.json.
/// </summary>
public static class L
{
    public static readonly IReadOnlyList<(string Code, string Name)> Languages = new[]
    {
        ("en", "English"), ("fa", "فارسی"), ("ar", "العربية"), ("tr", "Türkçe"), ("es", "Español"),
        ("fr", "Français"), ("de", "Deutsch"), ("pt", "Português"), ("ru", "Русский"), ("zh", "中文"),
    };

    private static Dictionary<string, string> _words = new();

    public static string Code { get; private set; } = "en";
    public static bool RightToLeft => Code is "fa" or "ar";

    /// <summary>Switches language; an empty code follows the system's, or English where that is not offered.</summary>
    public static void Use(string? code)
    {
        if (string.IsNullOrEmpty(code)) code = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        Code = Languages.Any(l => l.Code == code) ? code : "en";
        using var file = typeof(L).Assembly.GetManifestResourceStream($"Lang.{Code}.json");
        _words = file is null ? new() : JsonSerializer.Deserialize<Dictionary<string, string>>(file) ?? new();
    }

    public static string T(string english) => _words.TryGetValue(english, out var word) ? word : english;
    public static string F(string english, params object?[] values) => string.Format(T(english), values);
}
