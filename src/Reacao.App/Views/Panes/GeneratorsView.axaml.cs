using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Reacao.App.Views.Panes;

public partial class GeneratorsView : UserControl
{
    /// <summary>Contorno de destaque no gerador pronto.</summary>
    public static readonly IValueConverter Border = new FuncValueConverter<bool, Thickness>(ready => new Thickness(ready ? 1 : 0));

    /// <summary>Geradores ainda não prontos ficam apagados.</summary>
    public static readonly IValueConverter Dim = new FuncValueConverter<bool, double>(ready => ready ? 1 : 0.5);

    public GeneratorsView() => InitializeComponent();
}
