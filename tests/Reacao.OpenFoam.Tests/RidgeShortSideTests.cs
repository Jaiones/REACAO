using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Duas águas com a cumeeira paralela ao lado menor, caso que a Tabela 7 da NBR 6123:2023 não cobre. O gerador aplica a
/// tabela com as zonas pelo vão e pela cumeeira (ADR 0120, PR #790). Resultados do túnel em docs/benchmarks.md.
/// </summary>
public class RidgeShortSideTests
{
    /// <summary>
    /// Cumeeira de <paramref name="ridge"/> m ao longo de X, vão de <paramref name="span"/> m em Y, beiral a 6 m e θ = 10°.
    /// Panos 1 e 2: paredes de beiral y = 0 e y = vão; 3 e 4: oitões x = 0 e x = cumeeira. As águas se dividem ao longo da
    /// cumeeira nas bordas das zonas do vento a 0° (x da Tabela 7 e a/2): água voltada para −Y a partir de 10, para +Y a
    /// partir de 20, na ordem de x.
    /// </summary>
    internal static StructuralModel Gable(double ridge, double span)
    {
        const double eave = 6;
        var zr = eave + span / 2 * Math.Tan(10 * Math.PI / 180);
        Vector3 P(double x, double y, double z) => new(x, y, z);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(ridge, 0, 0), P(ridge, 0, eave), P(0, 0, eave)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, span, 0), P(0, span, eave), P(ridge, span, eave), P(ridge, span, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, eave), P(0, span / 2, zr), P(0, span, eave), P(0, span, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(ridge, 0, 0), P(ridge, span, 0), P(ridge, span, eave), P(ridge, span / 2, zr), P(ridge, 0, eave)]));
        var x = Math.Min(Math.Max(span / 3, ridge / 4), 2 * eave);
        double[] cuts = [0, .. new[] { x, ridge / 2 }.Where(c => c < ridge - 1e-6).Distinct().Order(), ridge];
        for (var i = 0; i + 1 < cuts.Length; i++)
        {
            var (x0, x1) = (cuts[i], cuts[i + 1]);
            m.SetLoadPanel(new LoadPanel(10 + i, [P(x0, 0, eave), P(x1, 0, eave), P(x1, span / 2, zr), P(x0, span / 2, zr)]));
            m.SetLoadPanel(new LoadPanel(20 + i, [P(x0, span / 2, zr), P(x1, span / 2, zr), P(x1, span, eave), P(x0, span, eave)]));
        }

        return m;
    }

    /// <summary>O gerador reconhece a cumeeira paralela ao lado menor nas três proporções e dá Ce a todas as águas.</summary>
    [Theory]
    [InlineData(20.0, 30.0)]
    [InlineData(20.0, 40.0)]
    [InlineData(15.0, 45.0)]
    public void Generator_covers_every_slope(double ridge, double span)
    {
        var m = Gable(ridge, span);
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [0.0, 90.0]);
        Assert.Contains(g.Warnings, w => w.StartsWith("Telhado com a cumeeira paralela ao lado menor"));
        foreach (var c in g.Cases)
            Assert.All(m.LoadPanels.Where(p => p.Id >= 10), p => Assert.Contains(c.Case.PanelLoads, l => l.Panel == p.Id));
    }
}
