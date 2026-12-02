using System.Globalization;
using Avalonia.Data.Converters;

namespace Reacao.App.Themes;

/// <summary>Opacidade cheia para verdadeiro e reduzida para falso (itens ainda não prontos).</summary>
public sealed class BoolToOpacity : IValueConverter
{
    public static BoolToOpacity Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? 1.0 : 0.55;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
