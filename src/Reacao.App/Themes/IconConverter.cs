using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Reacao.App.Themes;

/// <summary>Converte o nome do ícone (por exemplo "save") na geometria <c>Icon.save</c> dos recursos.</summary>
public sealed class IconConverter : IValueConverter
{
    public static IconConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string name || Application.Current is null)
            return null;
        return Application.Current.TryGetResource("Icon." + name, Application.Current.ActualThemeVariant, out var g) ? g as Geometry : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
