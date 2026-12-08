using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Pendências da frente Normas (pedido do consolidador de 08/12). Valores calculados à mão, à parte, pelas expressões
/// dos itens citados em cada teste.
/// </summary>
public class NormasPendenciasTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);
    private static readonly CompositeSlab Slab = new(0.12, 25e3, 24e6);
    private static readonly StudConnector Stud = new(0.019, 415e3);

    /// <summary>
    /// Viga mista com I monossimétrico (L.6.3.1.1). Com mesas iguais, o resultado é o do perfil duplamente simétrico
    /// das mesmas chapas. Com mesa inferior 250 × 16 e superior 150 × 12,5 (d = 400, t_w = 8): A_a = 88,47 cm²,
    /// T_ad = 2 010,7 kN; b = 2,5 m e laje de 12 cm, C_cd,max = 4 553 kN &gt; T_ad: caso a, a = T_ad/(0,85·f_cd·b) e
    /// M_Rd = T_ad·(d_1 + t_c − a/2), com d_1 do centro geométrico do perfil à face superior. A mesa inferior não passa
    /// de três vezes a superior (L.6.3.1.1.2), e na interação parcial entra ρ = ½·(A_fb/A_ft − 1).
    /// </summary>
    [Fact]
    public void CompositeBeamWithMonosymmetricSteel()
    {
        var equal = new MonoISection(0.4, 0.2, 0.0125, 0.2, 0.0125, 0.008);
        var plain = ISection.Welded3Plates(0.4, 0.2, 0.0125, 0.008);
        foreach (var studs in new[] { 60, 12 })
        {
            var a = Nbr8800CompositeBeam.Resistance(Nbr8800CompositeBeam.Monosymmetric(equal, Mr250, Slab, 10, 1.25, 1.25, Stud, studs, true));
            var b = Nbr8800CompositeBeam.Resistance(new CompositeBeam(plain, Mr250, Slab, 10, 1.25, 1.25, Stud, studs, true));
            Assert.Equal(b.Resistance, a.Resistance, 6);
            Assert.Equal(b.EffectiveInertia, a.EffectiveInertia, 12);
        }

        var mono = new MonoISection(0.4, 0.15, 0.0125, 0.25, 0.016, 0.008);
        var r = Nbr8800CompositeBeam.Resistance(Nbr8800CompositeBeam.Monosymmetric(mono, Mr250, Slab, 10, 1.25, 1.25, Stud, 60, true));
        var tad = mono.Area * 250e3 / 1.1;
        var depth = tad / (0.85 * Slab.EtaC * 25e3 / 1.4 * 2.5);
        Assert.Equal('a', r.Case);
        Assert.Equal(88.47e-4, mono.Area, 7);
        Assert.Equal(tad * (0.4 - mono.Centroid + 0.12 - depth / 2), r.Resistance, 6);

        var partial = Nbr8800CompositeBeam.Resistance(Nbr8800CompositeBeam.Monosymmetric(mono, Mr250, Slab, 10, 1.25, 1.25, Stud, 12, false));
        var rho = partial.Trail.Find("nbr8800.mista.interacao.minima")!.Symbols.Single(x => x.Name == "ρ").Value;
        Assert.Equal(0.5 * (0.25 * 0.016 / (0.15 * 0.0125) - 1), rho, 12);

        var heavy = new MonoISection(0.4, 0.1, 0.0125, 0.3, 0.016, 0.008);
        Assert.Throws<ArgumentException>(() => Nbr8800CompositeBeam.Resistance(Nbr8800CompositeBeam.Monosymmetric(heavy, Mr250, Slab, 10, 1.25, 1.25, Stud, 60, true)));
    }

    /// <summary>
    /// Cantoneira de abas desiguais 100 × 75 × 4,5 com b/t = 22 acima de 0,71·√(E/f_y) = 20,1 (5.3.5.4.4 e cúbica de 5.3.5.3): com as propriedades de
    /// catálogo (I_x, I_y, centro geométrico, r_mín) coerentes com as chapas, o resultado é o mesmo da conta pelas
    /// chapas; com r_mín menor (o raio da raiz muda as propriedades), a força cai, porque I_v cai.
    /// </summary>
    [Fact]
    public void UnequalAngleUsesCatalogProperties()
    {
        const double h = 0.10, b = 0.075, t = 0.0045;
        (double A, double X, double Y, double Ix, double Iy)[] p =
        {
            (t * h, t / 2, h / 2, t * h * h * h / 12, h * t * t * t / 12),
            ((b - t) * t, t + (b - t) / 2, t / 2, (b - t) * t * t * t / 12, t * Math.Pow(b - t, 3) / 12),
        };
        var area = p.Sum(x => x.A);
        var xc = p.Sum(x => x.A * x.X) / area;
        var yc = p.Sum(x => x.A * x.Y) / area;
        var ix = p.Sum(x => x.Ix + x.A * Math.Pow(x.Y - yc, 2));
        var iy = p.Sum(x => x.Iy + x.A * Math.Pow(x.X - xc, 2));
        var ixy = p.Sum(x => x.A * (x.X - xc) * (x.Y - yc));
        var imin = (ix + iy) / 2 - Math.Sqrt(Math.Pow((ix - iy) / 2, 2) + ixy * ixy);
        var j = (h + b - t) * t * t * t / 3;
        var catalog = new BuiltUpSections.Angle(area, ix, iy, xc, yc, j, h, b, t, Math.Sqrt(imin / area));
        var plates = catalog with { Xc = 0, Yc = 0 };
        var withCatalog = Nbr8800Compression.SingleAngle(catalog, 2.0, Mr250);
        Assert.Equal(Nbr8800Compression.SingleAngle(plates, 2.0, Mr250).Resistance, withCatalog.Resistance, 6);
        Assert.Contains("catálogo", withCatalog.Trail.Find("nbr8800.compressao.neuz")!.Symbols.Single(x => x.Name == "e0").Meaning);
        var root = catalog with { MinRadius = 0.97 * catalog.MinRadius };
        Assert.True(Nbr8800Compression.SingleAngle(root, 2.0, Mr250).Trail.Find("nbr8800.compressao.neuz")!.Value
            < withCatalog.Trail.Find("nbr8800.compressao.neuz")!.Value);
    }
}
