using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Prédio de vários pavimentos: força por pavimento e torção da excentricidade (ABNT NBR 6123:2023, 6.1.4).
/// </summary>
public class WindStoreyTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;

    /// <summary>Fachadas em panos de um pavimento por vão; cobertura plana. Planta por vértices (anti-horário).</summary>
    internal static StructuralModel Building((double X, double Y)[] plan, int floors, double storey, double bay)
    {
        var m = new StructuralModel();
        var id = 1;
        var h = floors * storey;
        for (var k = 0; k < plan.Length; k++)
        {
            var (a, b) = (plan[k], plan[(k + 1) % plan.Length]);
            var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            var n = Math.Max(1, (int)Math.Round(len / bay));
            for (var i = 0; i < n; i++)
            {
                double X(double t) => a.X + (b.X - a.X) * t;
                double Y(double t) => a.Y + (b.Y - a.Y) * t;
                var (t0, t1) = ((double)i / n, (double)(i + 1) / n);
                for (var f = 0; f < floors; f++)
                    m.SetLoadPanel(new LoadPanel(id++, [new(X(t0), Y(t0), f * storey), new(X(t1), Y(t1), f * storey),
                        new(X(t1), Y(t1), (f + 1) * storey), new(X(t0), Y(t0), (f + 1) * storey)]));
            }
        }
        m.SetLoadPanel(new LoadPanel(id, plan.Select(p => new Vector3(p.X, p.Y, h)).ToList()));
        return m;
    }

    private static Vector3 Force(IReadOnlyList<Vector3> o, PanelLoad l) => l.Direction switch
    {
        LoadDirection.LocalZ => PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o)),
        LoadDirection.GlobalX => new Vector3(l.Value * PlaneGeometry.Area(o), 0, 0),
        LoadDirection.GlobalY => new Vector3(0, l.Value * PlaneGeometry.Area(o), 0),
        _ => throw new NotSupportedException(l.Direction.ToString()),
    };

    internal static (Vector3 F, double Mz) Resultant(StructuralModel m, LoadCase c, Vector3 about)
    {
        var f = Vector3.Zero; var mz = 0.0;
        foreach (var l in c.PanelLoads)
        {
            var o = m.FindLoadPanel(l.Panel)!.Outline;
            var p = Force(o, l);
            var cx = o.Average(v => v.X) - about.X; var cy = o.Average(v => v.Y) - about.Y;
            f += p; mz += cx * p.Y - cy * p.X;
        }
        return (f, mz);
    }

    /// <summary>
    /// Planta 20 × 20 m, 6 pavimentos de 3 m, fachadas em 4 panos por lado e por pavimento: os casos e± torcem
    /// exatamente F·e, com e = 0,075·20 = 1,5 m (6.1.4), em torno do centro da planta. Antes do reescalonamento, a média
    /// por pano dava (1 − 1/4²)·F·e = 1,406 m.
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Eccentric_cases_twist_by_F_times_e(int baysPerSide)
    {
        var m = Building([(0, 0), (20, 0), (20, 20), (0, 20)], 6, 3, 20.0 / baysPerSide);
        var g = WindCaseGenerator.Generate(m, Code, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0.0], [0, 90], eccentric: true);
        foreach (var c in g.Cases)
        {
            var (f, mz) = Resultant(m, c.Case, new Vector3(10, 10, 0));
            var along = c.Direction == 0 ? f.X : f.Y;
            Assert.True(Math.Abs(Math.Abs(mz / along) - 1.5) < 0.02, $"{c.Case.Name}: F {along:0.0} kN, Mz {mz:0.0} kN·m, Mz/F {mz / along:0.000} m (0,075·20 = 1,5)");
        }
    }

    /// <summary>
    /// Planta em L (30 × 30 m com recorte de 15 × 15 m), 8 pavimentos de 3 m: a planta já torce sem excentricidade, então
    /// a conferência é a meia diferença entre e+ e e−, que tem de dar F·e com e = 0,075·30 = 2,25 m (largura do
    /// retângulo envolvente). A força por pavimento cresce com a altura (q(z)) e a soma dos pavimentos é a força total.
    /// </summary>
    [Fact]
    public void L_plan_eccentricity_and_storey_forces()
    {
        var m = Building([(0, 0), (30, 0), (30, 15), (15, 15), (15, 30), (0, 30)], 8, 3, 5);
        var g = WindCaseGenerator.Generate(m, Code, 35, 1, TerrainCategory.III, BuildingClass.B, 3, [0.0], [0, 90], eccentric: true);
        foreach (var d in new[] { 0.0, 90 })
        {
            var pair = g.Cases.Where(c => c.Direction == d && !c.Case.Name.Contains("canto")).ToList();
            var plus = Resultant(m, pair.Single(c => c.Case.Name.EndsWith("e+", StringComparison.Ordinal)).Case, new Vector3(15, 15, 0));
            var minus = Resultant(m, pair.Single(c => c.Case.Name.EndsWith("e−", StringComparison.Ordinal) || c.Case.Name.EndsWith("e-", StringComparison.Ordinal)).Case, new Vector3(15, 15, 0));
            var along = d == 0 ? (plus.F.X + minus.F.X) / 2 : (plus.F.Y + minus.F.Y) / 2;
            Assert.True(Math.Abs(Math.Abs((plus.Mz - minus.Mz) / 2 / along) - 2.25) < 0.03, $"{d}°: {(plus.Mz - minus.Mz) / 2 / along:0.000} m");

            // Força por pavimento (só as fachadas): soma dos panos do andar, na direção do vento.
            var storeys = new double[8];
            foreach (var l in pair[0].Case.PanelLoads)
            {
                var o = m.FindLoadPanel(l.Panel)!.Outline;
                if (o.All(v => Math.Abs(v.Z - o[0].Z) < 1e-9)) continue;   // cobertura
                var f = Force(o, l);
                storeys[(int)Math.Floor(o.Min(v => v.Z) / 3 + 1e-9)] += d == 0 ? f.X : f.Y;
            }
            Assert.All(storeys, x => Assert.True(x > 0));
            for (var k = 1; k < 8; k++) Assert.True(storeys[k] >= storeys[k - 1] - 1e-9, $"{d}°: andar {k} {storeys[k]:0.0} < {storeys[k - 1]:0.0}");
            Assert.Equal(d == 0 ? plus.F.X : plus.F.Y, storeys.Sum(), 1e-6 * along);
        }
    }

    /// <summary>
    /// Fachada num pano por pavimento: as paredes do canto reentrante de todos os andares, não só as do térreo, levam a
    /// sucção do canto (ADR 0120, decisão 11). Antes, só o pano que chegava ao chão era reconhecido.
    /// </summary>
    [Fact]
    public void Reentrant_rule_reaches_every_storey()
    {
        var m = Building([(0, 0), (30, 0), (30, 15), (15, 15), (15, 30), (0, 30)], 8, 3, 5);
        var g = WindCaseGenerator.Generate(m, Code, 35, 1, TerrainCategory.III, BuildingClass.B, 3, [0.0], [0]);
        // Face x = 15 (de y = 15 a 30), voltada para +X, sotavento a 0°: um pano por vão e por andar.
        var inner = m.LoadPanels.Where(p => p.Outline.All(v => Math.Abs(v.X - 15) < 1e-9)).Select(p => p.Id).ToHashSet();
        Assert.Equal(3 * 8, inner.Count);
        Assert.All(g.Memorial!.Panels.Where(t => inner.Contains(t.Panel)), t => Assert.Contains("canto reentrante", t.Zones));
    }
}
