using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Telhados múltiplos de tramos iguais no gerador (Tabelas 10 e 12 da ABNT NBR 6123:2023, p. 24 e 26): galpão de
/// 30 × 20 m, calha a 6 m, três tramos de a' = 10 m ao longo de X, cumeeiras paralelas a Y.
/// </summary>
public class WindMultiSpanTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static StructuralModel Walls(double length = 30)
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(length, 0, 0), P(length, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(length, 0, 0), P(length, 20, 0), P(length, 20, 6), P(length, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(3, [P(length, 20, 0), P(0, 20, 0), P(0, 20, 6), P(length, 20, 6)]));
        m.SetLoadPanel(new LoadPanel(4, [P(0, 20, 0), P(0, 0, 0), P(0, 0, 6), P(0, 20, 6)]));
        return m;
    }

    // Duas águas por tramo, cumeeira a 8 m no meio do tramo: θ = atan(2/5).
    private static StructuralModel Symmetric()
    {
        var m = Walls();
        for (var k = 0; k < 3; k++)
        {
            var x = 10.0 * k;
            m.SetLoadPanel(new LoadPanel(10 + 2 * k, [P(x, 0, 6), P(x + 5, 0, 8), P(x + 5, 20, 8), P(x, 20, 6)]));
            m.SetLoadPanel(new LoadPanel(11 + 2 * k, [P(x + 5, 0, 8), P(x + 10, 0, 6), P(x + 10, 20, 6), P(x + 5, 20, 8)]));
        }
        return m;
    }

    // Shed: água de 6 m a 8 m subindo para +X e face vertical de 8 m a 6 m no fim de cada tramo.
    private static StructuralModel Sawtooth(int spans = 3)
    {
        var m = Walls(10.0 * spans);
        for (var k = 0; k < spans; k++)
        {
            var x = 10.0 * k;
            m.SetLoadPanel(new LoadPanel(10 + 2 * k, [P(x, 0, 6), P(x + 10, 0, 8), P(x + 10, 20, 8), P(x, 20, 6)]));
            m.SetLoadPanel(new LoadPanel(11 + 2 * k, [P(x + 10, 0, 6), P(x + 10, 20, 6), P(x + 10, 20, 8), P(x + 10, 0, 8)]));
        }
        return m;
    }

    private static WindGeneration Run(StructuralModel m, double direction) =>
        WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [direction]);

    // Pressão externa no pano (positiva empurrando para dentro) dividida por q: deve ser o Ce.
    private static double Ce(StructuralModel m, WindGeneration g, int panel, Vector3 outward)
    {
        var n = PlaneGeometry.Normal(m.FindLoadPanel(panel)!.Outline);
        var force = n * g.Cases.Single().Case.PanelLoads.Single(l => l.Panel == panel).Value;
        return -Vector3.Dot(force, outward) / g.DynamicPressure;
    }

    private static Vector3 UpOf(StructuralModel m, int panel)
    {
        var n = PlaneGeometry.Normal(m.FindLoadPanel(panel)!.Outline);
        return n.Z >= 0 ? n : n * -1;
    }

    [Fact]
    public void SymmetricAcrossRidgesUsesSpanZones()
    {
        var m = Symmetric();
        var theta = Math.Atan(2.0 / 5) * 180 / Math.PI;
        var ce = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.Symmetric, theta, 0).Ce;
        var g = Run(m, 0);
        var expected = new[] { "a*", "b*", "c*", "d*", "x*", "z*" };
        // A água de barlavento das naves seguintes (c*, x*) leva ao menos b* (túnel virtual, ADR 0120).
        for (var i = 0; i < 6; i++)
            Assert.Equal(i is 2 or 4 ? Math.Min(ce[expected[i]], ce["b*"]) : ce[expected[i]], Ce(m, g, 10 + i, UpOf(m, 10 + i)), 6);
        Assert.Contains(g.Warnings, w => w.StartsWith("Telhado múltiplo: 3 tramos") && w.Contains("túnel virtual"));

        // Vento a 180°: a* passa a ser a água de x = 25 a 30, voltada para +X.
        var back = Run(m, 180);
        Assert.Equal(ce["a*"], Ce(m, back, 15, UpOf(m, 15)), 6);
        Assert.Equal(ce["z*"], Ce(m, back, 10, UpOf(m, 10)), 6);
    }

    /// <summary>α = 90°: b1 até h = 6 m da borda de barlavento, b2 no resto (b3 sobe para b2 pelo túnel virtual): média (6·b1 + 14·b2)/20.</summary>
    [Fact]
    public void SymmetricAlongRidgesUsesEdgeStrips()
    {
        var m = Symmetric();
        var ce = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.Symmetric, 20, 90).Ce;
        var g = Run(m, 90);
        // A média na área é por pontos de integração: o degrau entre faixas dá erro da ordem de 0,01.
        Assert.Equal((6 * ce["b1"] + 14 * ce["b2"]) / 20, Ce(m, g, 12, UpOf(m, 12)), 0.015);
    }

    /// <summary>
    /// Duas naves de duas águas, 20 × 20 m, calha a 6 m, cumeeira a 8 m (Ponte OpenFOAM, malhas grossa e média): a 0° a
    /// 1ª água da 2ª nave deu −0,48 / −0,53 e a 90° todas as águas −0,59 a −0,64. O gerador fica no lado seguro.
    /// </summary>
    [Fact]
    public void TwoSymmetricSpansStayOnTheSafeSideOfTheTunnel()
    {
        var m = Walls(20);
        for (var k = 0; k < 2; k++)
        {
            var x = 10.0 * k;
            m.SetLoadPanel(new LoadPanel(10 + 2 * k, [P(x, 0, 6), P(x + 5, 0, 8), P(x + 5, 20, 8), P(x, 20, 6)]));
            m.SetLoadPanel(new LoadPanel(11 + 2 * k, [P(x + 5, 0, 8), P(x + 10, 0, 6), P(x + 10, 20, 6), P(x + 5, 20, 8)]));
        }
        Assert.True(Ce(m, Run(m, 0), 12, UpOf(m, 12)) <= -0.53);
        var along = Run(m, 90);
        for (var p = 10; p <= 13; p++) Assert.True(Ce(m, along, p, UpOf(m, p)) <= -0.64);
    }

    /// <summary>Shed (Tabela 12): vento a 180° bate nas faces verticais (α = 0°), e a* é o tramo de x = 20 a 30.</summary>
    [Fact]
    public void SawtoothVerticalFacesFollowTable12()
    {
        var m = Sawtooth();
        var theta = Math.Atan(2.0 / 10) * 180 / Math.PI;
        var ce = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.VerticalFace, theta, 0).Ce;
        var g = Run(m, 180);
        Assert.Equal(ce["a*"], Ce(m, g, 15, new Vector3(1, 0, 0)), 6);
        Assert.Equal(ce["b*"], Ce(m, g, 14, UpOf(m, 14)), 6);
        Assert.Equal(ce["x*"], Ce(m, g, 11, new Vector3(1, 0, 0)), 6);
        Assert.Equal(ce["z*"], Ce(m, g, 10, UpOf(m, 10)), 6);
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("Planta não retangular"));

        var with = Run(m, 0); // vento de −X: α = 180°
        var ce180 = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.VerticalFace, theta, 180).Ce;
        Assert.Equal(Math.Min(ce180["z*"], -0.65), Ce(m, with, 10, UpOf(m, 10)), 6); // túnel (decisão de 01/01/2027)
        Assert.Equal(ce180["d*"], Ce(m, with, 12, UpOf(m, 12)), 6);                   // tramo do meio: tabela
        Assert.Equal(Math.Min(ce180["b*"], -0.30), Ce(m, with, 14, UpOf(m, 14)), 6);
    }

    /// <summary>
    /// Shed de dois tramos com o vento pelas costas das faces verticais (vento a 0°, α = 180° da Tabela 12). O túnel virtual
    /// (malha média, 10H) deu −0,64 na água de barlavento (z*, pano 10) e −0,26 na do último tramo (b*, pano 12), contra −0,2 e
    /// −0,1 da tabela; por decisão do João (01/01/2027) elas levam −0,65 e −0,30. As faces verticais seguem a tabela (x* −0,4 e
    /// a* −0,2; túnel −0,37 e −0,24).
    /// </summary>
    [Fact]
    public void SawtoothWithWindOnItsBackTakesTheTunnelSuction()
    {
        var m = Sawtooth(2);
        var theta = Math.Atan(2.0 / 10) * 180 / Math.PI;
        var ce180 = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.VerticalFace, theta, 180).Ce;
        Assert.Equal(-0.2, ce180["z*"], 6);
        Assert.Equal(-0.1, ce180["b*"], 6);
        var g = Run(m, 0);
        Assert.Equal(-0.65, Ce(m, g, 10, UpOf(m, 10)), 6);
        Assert.Equal(-0.30, Ce(m, g, 12, UpOf(m, 12)), 6);
        Assert.Equal(ce180["x*"], Ce(m, g, 11, new Vector3(1, 0, 0)), 6);
        Assert.Equal(ce180["a*"], Ce(m, g, 13, new Vector3(1, 0, 0)), 6);
        Assert.Contains("(−0,65 e −0,30)", g.Memorial!.ToText());
    }

    /// <summary>
    /// Shed de dois tramos (20 × 20 m): com só duas águas inclinadas ele também é telhado múltiplo (Tabela 12), não duas
    /// águas com lanternim e platibanda (achado da ponte OpenFOAM). Vento a 180°: a face vertical de x = 20 é a* e a de
    /// x = 10, x*.
    /// </summary>
    [Fact]
    public void TwoSpanSawtoothIsMultiSpan()
    {
        var m = Sawtooth(2);
        var theta = Math.Atan(2.0 / 10) * 180 / Math.PI;
        var ce = Nbr6123.Edition2023.Coefficients.MultiSpan(MultiSpanRoof.VerticalFace, theta, 0).Ce;
        var g = Run(m, 180);
        Assert.Contains(g.Warnings, w => w.StartsWith("Telhado múltiplo: 2 tramos"));
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("Lanternim") || w.StartsWith("Platibanda") || w.StartsWith("Telhado com a cumeeira"));
        Assert.Equal(ce["a*"], Ce(m, g, 13, new Vector3(1, 0, 0)), 6);
        Assert.Equal(ce["b*"], Ce(m, g, 12, UpOf(m, 12)), 6);
        Assert.Equal(ce["x*"], Ce(m, g, 11, new Vector3(1, 0, 0)), 6);
        Assert.Equal(ce["z*"], Ce(m, g, 10, UpOf(m, 10)), 6);
    }
}
