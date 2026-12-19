using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento em barras por área de sombra (8.3 e 8.5 da ABNT NBR 6123:2023): Fa = Ca·q·Ae, com Ae a projeção das barras
/// no plano perpendicular ao vento. Conferido em solução fechada: a resultante das cargas é Ca·q·Ae.
/// </summary>
public class MemberWindLoadsTests
{
    private static readonly Material Steel = new("aço", 200e6, 0, 77e6);

    // Seção retangular de 0,10 m em y local e 0,20 m em z local.
    private static readonly Section Box = Section.Plane("caixa", 1e-3, 1e-5) with { Bounds = new SectionBounds(-0.05, 0.05, -0.10, 0.10) };

    private static Member Bar(int id, double x0, double y0, double z0, double x1, double y1, double z1, Section? s = null) =>
        new(id, new Node(2 * id, x0, y0, z0), new Node(2 * id + 1, x1, y1, z1), s ?? Box, Steel);

    /// <summary>
    /// Barra horizontal ao longo de Y, vento em X: x local = Y, y local = −X, z local = Z. O vento vê a altura (z local),
    /// c = 0,20 m, sen α = 1: q·Ca·c = 1·2·0,2 = 0,4 kN/m em X.
    /// </summary>
    [Fact]
    public void HorizontalBarAcrossTheWind()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 5, 0)], ca: 2.0, pressure: _ => 1.0, direction: 0);
        var load = Assert.Single(w.Case.UniformLoads);
        Assert.Equal(LoadDirection.GlobalX, load.Direction);
        Assert.Equal(0.4, load.Value, 1e-12);
        Assert.Equal(1.0, w.ShadowArea, 1e-12);
        Assert.Equal(LoadNature.Wind, w.Case.Nature);
    }

    /// <summary>Barra paralela ao vento não recebe carga; diagonal a 45° no plano XZ projeta ℓ·sen 45°.</summary>
    [Fact]
    public void InclinationUsesSine()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 5, 0, 0), Bar(2, 0, 0, 0, 3, 0, 3)], 1.0, _ => 1.0, 0);
        var load = Assert.Single(w.Case.UniformLoads);
        Assert.Equal(2, load.Member.Id);
        // Diagonal em XZ: a seção vista pelo vento é a largura em y local (0,10 m), que fica horizontal.
        Assert.Equal(0.10 * Math.Sqrt(0.5), load.Value, 1e-12);
        Assert.Equal(0.10 * 3, w.ShadowArea, 1e-12);
    }

    /// <summary>Vento oblíquo: a carga se divide em X e Y e a resultante é Ca·q·c·sen α na direção do vento.</summary>
    [Fact]
    public void ObliqueWindSplitsIntoXAndY()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 0, 4)], 1.5, z => 2.0, 30);
        Assert.Equal(2, w.Case.UniformLoads.Count);
        var fx = w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalX).Value;
        var fy = w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalY).Value;
        // Pilar vertical: y local = Y, z local = −X; vento a 30° vê 0,10·cos 30° + 0,20·sen 30°.
        var c = 0.10 * Math.Cos(Math.PI / 6) + 0.20 * 0.5;
        Assert.Equal(1.5 * 2.0 * c, Math.Sqrt(fx * fx + fy * fy), 1e-12);
        Assert.Equal(Math.Tan(Math.PI / 6), fy / fx, 1e-12);
    }

    [Fact]
    public void PressureIsTakenAtMidHeight()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 2, 0, 0, 6)], 1.0, z => z, 0);
        // Pilar com vento em X vê a largura em y local (0,10 m); q no meio, z = 4.
        Assert.Equal(4 * 0.10, Assert.Single(w.Case.UniformLoads).Value, 1e-12);
    }

    [Fact]
    public void TubeUsesItsDiameter()
    {
        var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Shape == ProfileShape.CircularTube));
        var tube = catalog.Profiles.First(p => p.Shape == ProfileShape.CircularTube);
        var section = tube.ToCoreSection() with { Profile = new CatalogReference(catalog.Name, tube.Designation) };
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 0, 3, section)], 1.0, _ => 1.0, 45);
        Assert.Equal(tube["d"] / 1000, w.ShadowArea / 3, 1e-9); // catálogo em mm
    }

    [Fact]
    public void SectionWithoutBoundsIsSkippedWithWarning()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 5, 0, Section.Plane("x", 1e-3, 1e-5))], 1.0, _ => 1.0, 0);
        Assert.Empty(w.Case.UniformLoads);
        Assert.Single(w.Warnings);
    }

    /// <summary>q(z) = 0,613·(V0·S1·S2·S3)²: V0 = 40, Cat. II, classe B, z = 10 m, grupo 2.</summary>
    [Fact]
    public void PressureFollowsS2()
    {
        var code = Nbr6123.Edition2023;
        var q = MemberWindLoads.Pressure(code, 40, 1.0, TerrainCategory.II, BuildingClass.B, 2, groundZ: 1);
        var s2 = code.S2(TerrainCategory.II, BuildingClass.B, 10).Value;
        var s3 = code.S3(2).Value;
        Assert.Equal(0.613 * Math.Pow(40 * s2 * s3, 2) / 1000, q(11), 1e-9);
    }
}
