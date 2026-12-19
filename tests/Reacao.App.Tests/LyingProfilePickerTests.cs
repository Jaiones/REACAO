using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Perfil deitado pela janela de seção (ADR 0032 e 0046): as inércias trocam de eixo e o desenho vira deitado.</summary>
public sealed class LyingProfilePickerTests
{
    private static readonly System.Globalization.CultureInfo PtBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    [Fact]
    public void Lying_swaps_the_inertias_and_marks_the_axis()
    {
        var vm = new SectionPickerViewModel(PtBr, "W 200 x 15,0");
        var upright = vm.Result!;
        Assert.Equal(SectionAxis.X, upright.AxisOnLocalY);

        vm.Lying = true;
        var lying = vm.Result!;
        Assert.Equal(SectionAxis.Y, lying.AxisOnLocalY);
        Assert.Equal((upright.InertiaZ, upright.InertiaY), (lying.InertiaY, lying.InertiaZ));
        Assert.Equal(upright.Name, lying.Name);
        Assert.True(lying.InertiaY < lying.InertiaZ);
    }
}
