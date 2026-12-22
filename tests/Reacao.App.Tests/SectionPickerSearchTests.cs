using Reacao.App.ViewModels;
using Xunit;

namespace Reacao.App.Tests;

// Busca da janela de perfis com o nome escrito de outro jeito (W 310 x 38,7 da tabela Gerdau; em polegadas, W 12 x 26).
public sealed class SectionPickerSearchTests
{
    [Theory]
    [InlineData("w310x38.7")]
    [InlineData("W 310x38,70")]
    [InlineData("W12X26")]
    public void Variacoes_de_escrita_acham_o_perfil(string search)
    {
        var vm = new SectionPickerViewModel(System.Globalization.CultureInfo.InvariantCulture) { Search = search };
        Assert.Contains(vm.Profiles, p => p.Designation == "W 310 x 38,7");
    }
}
