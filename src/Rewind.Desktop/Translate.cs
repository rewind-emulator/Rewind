using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Rewind.Core.Services;

namespace Rewind.Desktop;

/// <summary>A fixed text in the user's language: {r:T 'Settings'}.</summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension(string text) => Text = text;
    public string Text { get; }
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}

/// <summary>Translates a bound text; with a parameter such as 'Cloud: {0}', the bound value goes into it.</summary>
public sealed class TranslateConverter : IValueConverter
{
    public static TranslateConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is string format ? L.F(format, value) : value is string text ? L.T(text) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
