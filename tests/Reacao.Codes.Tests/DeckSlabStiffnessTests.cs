using Reacao.Catalogs.Slabs;
using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.Codes.Tests;

// Laje mista no cálculo: a inércia é a média da seção não fissurada com a fissurada (EN 1994-1-1:2004, 9.8.2(5)). A conta
// fechada é conferida com a seção fatiada em 20 mil camadas, e o peso com o consumo de concreto do catálogo da Metform
// (Steel Deck MF-75, laje de 150 mm: 0,1125 m³/m²).
public class DeckSlabStiffnessTests
{
    [Theory]
    [InlineData(0.075)]
    [InlineData(0.040)] // chapa baixa em concreto fino
    public void Matches_the_section_cut_in_layers(double tc)
    {
        const double e = 24e6, hf = 0.075, n = 200e6 / e;
        var deck = Assert.IsType<SteelDeck>(SlabCatalog.Embedded.Find("MF-75"));
        var r = DeckSlabStiffness.Of(deck, 0.8, tc, e, 25)!;

        double area = 1112e-6 * n, own = 1017138e-12 * n, d = tc + hf - 0.03749;
        double Width(double x) => x <= tc ? 1 : (274 - 119 - (155 - 119) * (x - tc) / hf) / 274; // concreto em x, do topo
        double Section(double axisLimit, out double axis)
        {
            const int layers = 20_000;
            var dx = (tc + hf) / layers;
            double a = area, s = area * d, i0 = own + area * d * d;
            for (var k = 0; k < layers; k++)
            {
                var x = (k + 0.5) * dx;
                if (x > axisLimit)
                    break;
                var w = Width(x) * dx;
                (a, s, i0) = (a + w, s + w * x, i0 + w * x * x);
            }

            axis = s / a;
            return i0 - a * axis * axis;
        }

        var uncracked = Section(double.MaxValue, out _);
        var limit = tc;
        double cracked = 0;
        for (var k = 0; k < 200; k++) // eixo da seção fissurada por aproximações, até a capa
        {
            cracked = Section(limit, out var axis);
            limit = Math.Min(tc, (limit + axis) / 2);
        }

        Assert.Equal(1, r.Inertia / ((uncracked + cracked) / 2), 3);
        Assert.Equal(25 * (0.1125 - 0.075) + 1112e-6 * 77, r.WeightWithoutTopping, 9);
    }

    [Fact]
    public void Needs_the_rib_geometry() =>
        Assert.Null(DeckSlabStiffness.Of(Assert.IsType<SteelDeck>(SlabCatalog.Embedded.Find("MBP-SD-75")), 0.8, 0.075, 24e6, 25));
}
