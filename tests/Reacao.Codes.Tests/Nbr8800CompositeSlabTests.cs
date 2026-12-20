using Reacao.Catalogs.Slabs;
using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Lajes mistas de aço e concreto, Anexo N da ABNT NBR 8800:2024, conferidas em valores calculados à mão com as
/// expressões da norma (N.2.2, N.3.1.1.2, N.3.1.2.1 e N.3.1.3), por metro de largura. Fôrma de 50 mm, A_F,ef =
/// 997 mm²/m, e = 26,13 mm (MF-50, 0,80 mm, do catálogo), f_y = 280 MPa, concreto C25.
/// </summary>
public class Nbr8800CompositeSlabTests
{
    private static readonly DeckSection Deck = new(0.05, 0.00076, 997e-6, 0.02613, 0.025, 2e-5);

    [Fact]
    public void Linha_neutra_acima_da_forma()
    {
        var slab = new CompositeSlab(0.10, 25e3, 25e6);
        var r = Nbr8800CompositeSlab.PositiveMoment(Deck, slab, 280e3);

        var npa = 997e-6 * 280e3 / 1.10;
        var a = npa / (0.85 * 25e3 / 1.4);
        Assert.Equal(npa * (0.15 - 0.02613 - 0.5 * a), r.Resistance, 9); // ≈ 29,3 kN·m/m
        Assert.Contains("acima", r.Trail.Title);
    }

    [Fact]
    public void Linha_neutra_na_forma()
    {
        var slab = new CompositeSlab(0.01, 25e3, 25e6);
        var r = Nbr8800CompositeSlab.PositiveMoment(Deck, slab, 280e3);

        var npa = 997e-6 * 280e3 / 1.10;
        var ncf = 0.85 * 0.01 * 25e3 / 1.4;
        var mpa = 2e-5 * 280e3 / 1.10;
        var mpr = Math.Min(1.25 * mpa * (1 - ncf / npa), mpa);
        var y = 0.06 - 0.005 - 0.025 + (0.025 - 0.02613) * ncf / npa;
        Assert.Equal(ncf * y + mpr, r.Resistance, 9);
    }

    [Fact]
    public void Cisalhamento_longitudinal_m_k_e_vertical()
    {
        var slab = new CompositeSlab(0.10, 25e3, 25e6);
        var ls = Nbr8800CompositeSlab.UniformShearSpan(3.0);
        Assert.Equal(0.75, ls, 12);
        var v = Nbr8800CompositeSlab.LongitudinalShear(Deck, slab, m: 100e3, k: 100, gammaSl: 1.25, shearSpan: ls);
        Assert.Equal((0.15 - 0.02613) / 1.25 * (100e3 * 997e-6 / 0.75 + 100), v.Resistance, 9);

        var fctd = 0.21 * Math.Pow(25, 2.0 / 3) * 1000 / 1.4;
        var vc = 0.25 * fctd * 1.2 * 0.01 / 0.3;
        Assert.Equal(vc, Nbr8800CompositeSlab.VerticalShear(0.01, 0.3, 25e3).Resistance, 9);
        Assert.Equal(0.285 * 5 * 1000 * 0.01 / 0.3, Nbr8800CompositeSlab.VerticalShear(0.01, 0.3, 25e3, deckShear: 100).Resistance, 9);
    }

    [Fact]
    public void Flecha_inicial_e_secao_pelo_catalogo()
    {
        Assert.Equal(2.7 / 180, Nbr8800CompositeSlab.InitialDeflectionLimit(2.7), 12);
        Assert.Equal(0.020, Nbr8800CompositeSlab.InitialDeflectionLimit(4.0), 12);

        var mf50 = SlabCatalog.Embedded.SteelDecks.Single(d => d.Designation == "MF-50");
        var s = DeckSection.FromCatalog(mf50, 0.8);
        Assert.Equal(997e-6, s.Area, 12);
        Assert.Equal(0.02613, s.Centroid, 12);
        Assert.Equal(0.00076, s.Thickness, 12);
        Assert.Equal(0.025, s.PlasticAxis, 9); // nervura simétrica: metade da altura
        Assert.True(s.PlasticModulus > 0);

        var noGeometry = SlabCatalog.Embedded.SteelDecks.Single(d => d.Designation == "MBP-SD-50");
        Assert.Throws<NotSupportedException>(() => DeckSection.FromCatalog(noGeometry, 0.8));
    }
}
