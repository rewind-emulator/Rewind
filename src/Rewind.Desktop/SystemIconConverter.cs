using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Rewind.Desktop;

/// <summary>A console's name ("PlayStation 2") to its picture, bundled with the app. Unknown consoles show nothing.</summary>
public sealed class SystemIconConverter : IValueConverter
{
    public static readonly SystemIconConverter Instance = new();
    private static readonly Dictionary<string, Bitmap?> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string name) return null;
        var file = new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        lock (Cache)
        {
            if (Cache.TryGetValue(file, out var cached)) return cached;
            try { return Cache[file] = new Bitmap(AssetLoader.Open(new Uri($"avares://Rewind.Desktop/Assets/Systems/{file}.png"))); }
            catch (Exception e) when (e is IOException or FileNotFoundException) { return Cache[file] = null; }
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
