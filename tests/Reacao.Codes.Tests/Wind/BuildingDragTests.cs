using Reacao.Codes.Wind;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Figura 4 da NBR 6123:2023 (6.1.2) digitalizada. Conferência: J. M. de Araújo, <i>Projeto Estrutural de Edifícios de
/// Concreto Armado</i>, 4. ed., Editora Dunas, 2021, cap. 6 (p. 117 a 125), lê Ca = 1,33 com ℓ1/ℓ2 = 1,53 e h/ℓ1 = 1,80, e
/// Ca = 1,10 com 0,65 e 2,76; o TCC de Paiva (UFRJ Macaé, 2023), no mesmo prédio, lê os mesmos valores.
/// </summary>
public class BuildingDragTests
{
    [Theory]
    [InlineData(1.53, 1.80, 1.33)]
    [InlineData(0.65, 2.76, 1.10)]
    public void Book_readings(double ratio, double slenderness, double published) =>
        Assert.Equal(published, BuildingDrag.LowTurbulence(ratio, slenderness), 0.02);

    [Fact]
    public void Grows_with_slenderness_and_stays_in_the_figure()
    {
        foreach (var r in new[] { 0.25, 0.4, 0.7, 1.0, 1.5, 2.5, 4.0 })
        {
            var prev = 0.0;
            foreach (var v in new[] { 0.5, 1, 2, 4, 8, 16, 32, 40 })
            {
                var ca = BuildingDrag.LowTurbulence(r, v);
                Assert.InRange(ca, 0.6, 2.2);
                Assert.True(ca >= prev - 1e-9, $"ℓ1/ℓ2 = {r}, h/ℓ1 = {v}: {ca:0.00} < {prev:0.00}");
                prev = ca;
            }
        }
        // Fora dos limites, preso à borda.
        Assert.Equal(BuildingDrag.LowTurbulence(4, 0.5), BuildingDrag.LowTurbulence(6, 0.3), 9);
    }
}
