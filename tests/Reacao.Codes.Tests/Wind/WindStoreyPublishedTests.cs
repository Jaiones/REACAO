using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Prédio de vários pavimentos contra um exemplo publicado aberto: Costa, J. P. D., "A influência do efeito de vento na
/// análise estrutural de edifícios", monografia do Curso de Especialização em Estruturas da UFMG (Repositório UFMG),
/// Seção 5.1, Tabela 5.1 (p. 31–32). Edifício de 8 pavimentos de 2,70 m (h = 21,6 m), planta 32 × 9 m, Belo Horizonte:
/// V0 = 33 m/s, S1 = 1, categoria V, classe B, grupo 2 (S3 = 1), NBR 6123:1988; força de arrasto por pavimento com o Ca da
/// edificação inteira (Figura 4), média de baixa e alta turbulência: Ca,x = 1,235 (vento contra a face de 32 m) e
/// Ca,y = 0,765 (contra a de 9 m).
/// O Reação carrega cada pano de fachada pelos Ce da Tabela 4 com q na cota do pano; a monografia usa o Ca global com q
/// no topo do pavimento. Abaixo de 10 m a monografia mantém o S2 de 10 m (0,720) na categoria V, e o Reação, na edição de
/// 1988, segue a fórmula até o chão (como Pinheiro em WindTextbookTests); por isso só os pavimentos acima de 10,8 m são
/// comparados. O que se confere: o q do topo (437 N/m²), a força de cada um desses pavimentos contra a face de 32 m 5 a
/// 20 % acima da monografia (a soma dos Ce de barlavento e sotavento passa do Ca de 1,235) e, contra a de 9 m, acima.
/// A torção do caso excêntrico é F·e com e = 0,075·32 = 2,4 m (6.1.4).
/// </summary>
public class WindStoreyPublishedTests
{
    // Tabela 5.1 da monografia, kN por pavimento, do 1º ao 8º.
    private static readonly double[] FaX = [36.93, 36.93, 36.93, 37.36, 40.13, 42.54, 44.69, 46.64];
    private static readonly double[] FaY = [6.43, 6.43, 6.43, 6.51, 6.99, 7.41, 7.79, 8.13];

    private static StructuralModel Facades()
    {
        // Só as fachadas: a força de arrasto do exemplo não tem cobertura (e a edição de 1988 não tem as tabelas de telhado).
        var b = WindStoreyTests.Building([(0, 0), (32, 0), (32, 9), (0, 9)], 8, 2.7, 4);
        var m = new StructuralModel();
        foreach (var p in b.LoadPanels.Where(p => p.Outline.Any(v => v.Z < 21.6 - 1e-6)))
            m.SetLoadPanel(p);
        return m;
    }

    private static double[] PerStorey(StructuralModel m, LoadCase c, bool alongY)
    {
        var per = new double[8];
        foreach (var l in c.PanelLoads)
        {
            var o = m.FindLoadPanel(l.Panel)!.Outline;
            var f = PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o));
            per[(int)Math.Floor(o.Min(v => v.Z) / 2.7 + 1e-6)] += alongY ? f.Y : f.X;
        }
        return per;
    }

    [Fact]
    public void Storey_forces_against_the_published_building()
    {
        var m = Facades();
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition1988, 33, 1, TerrainCategory.V, BuildingClass.B, 2, [0.0], [0, 90]);
        Assert.Contains(g.Warnings, w => w.Contains("q = 0,437 kN/m² no topo", StringComparison.Ordinal)); // 437,13 N/m² na Tabela 5.1

        // Vento contra a face de 32 m (o "vento X" da monografia; 90° aqui).
        var x = PerStorey(m, g.Cases.Single(c => c.Direction == 90).Case, alongY: true);
        var msg = string.Join(" ", x.Select(v => v.ToString("0.0")));
        // Acima de 10,8 m o S2 é o mesmo nos dois cálculos: andar a andar sobra a razão dos coeficientes (Ce de barlavento
        // mais sotavento sobre o Ca) e a cota do q (no meio do pano aqui, no topo do pavimento na monografia).
        for (var k = 4; k < 8; k++)
            Assert.True(x[k] / FaX[k] is > 1.05 and < 1.2, $"pavimento {k + 1}: {x[k]:0.00} contra {FaX[k]} kN ({msg})");
        for (var k = 1; k < 8; k++)
            Assert.True(x[k] > x[k - 1], msg);

        // Vento contra a face de 9 m: pelos panos, acima do Ca da Figura 4 nos mesmos pavimentos.
        var y = PerStorey(m, g.Cases.Single(c => c.Direction == 0).Case, alongY: false);
        for (var k = 4; k < 8; k++)
            Assert.True(y[k] > FaY[k], $"pavimento {k + 1}: {y[k]:0.00} contra {FaY[k]} kN");

        // Torção do caso excêntrico em torno do centro da planta: F·e, e = 0,075·32 m.
        var e = WindCaseGenerator.Generate(m, Nbr6123.Edition1988, 33, 1, TerrainCategory.V, BuildingClass.B, 2, [0.0], [90], eccentric: true);
        var twisted = e.Cases.Select(c => (c.Case.Name, R: WindStoreyTests.Resultant(m, c.Case, new Vector3(16, 4.5, 0))))
            .Where(c => Math.Abs(c.R.Mz) > 1).ToList();
        Assert.Equal(2, twisted.Count); // e+ e e−
        Assert.All(twisted, c => Assert.True(Math.Abs(Math.Abs(c.R.Mz / c.R.F.Y) - 2.4) < 0.02, $"{c.Name}: Mz/F = {c.R.Mz / c.R.F.Y:0.000} m"));
    }
}
