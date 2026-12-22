using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Rewind.Desktop;

/// <summary>
/// Turns a picture's path into a bitmap, decoded no wider than the parameter (default 400 px): box art on
/// disk can be much larger than a card, and a library holds hundreds of them. A broken file shows nothing.
/// </summary>
public sealed class PathToBitmapConverter : IValueConverter
{
    public static readonly PathToBitmapConverter Instance = new();
    private static readonly Dictionary<string, Bitmap?> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || path.Length == 0) return null;
        var width = parameter is string text && int.TryParse(text, out var w) ? w : 400;
        var key = $"{width}|{path}";
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            if (Cache.Count > 400) Cache.Clear();
            try
            {
                using var stream = File.OpenRead(path);
                return Cache[key] = Bitmap.DecodeToWidth(stream, width);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                return Cache[key] = null;
            }
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
