using System.Globalization;
using Xunit;

namespace Reacao.OpenFoam.Tests;

// O aviso da entrada vai para a tela e para o memorial em português: vírgula decimal mesmo numa máquina em inglês
// (no teste da tela saía "Vk(h = 8 m) = 28.82 m/s", 02/01/2027).
public sealed class OpenFoamInletNoteCultureTests
{
    [Fact]
    public void Aviso_da_entrada_usa_virgula()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var note = Assert.Single(OpenFoamCaseTests.Build(0).Warnings, w => w.StartsWith("Entrada:", StringComparison.Ordinal));
            // Galpão de 8 m, categoria III: u* = 3,3336 m/s (conta de Inlet_turbulence_by_Richards_and_Hoxey).
            Assert.Contains("u* = 3,334 m/s", note, StringComparison.Ordinal);
            Assert.Contains("z0 = 0,3 m", note, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
