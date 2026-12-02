using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace Reacao.App.Localization;

/// <summary>
/// Texto traduzido no XAML: <c>Text="{l:Tr status.units}"</c>. Acompanha a troca de idioma.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key) => Key = key;

    /// <summary>Chave do texto.</summary>
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding($"[{Key}]")
        {
            Source = Localizer.Instance,
            Mode = BindingMode.OneWay,
        };
}
