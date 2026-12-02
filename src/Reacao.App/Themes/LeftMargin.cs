using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Reacao.App.Themes;

/// <summary>Converte um recuo em pixels numa margem só à esquerda.</summary>
public sealed class LeftMargin : IValueConverter
{
    public static LeftMargin Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new Thickness(value is double d ? d : 0, 0, 0, 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
