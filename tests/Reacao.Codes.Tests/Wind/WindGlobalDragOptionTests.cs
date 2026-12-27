using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento estático pela força de arrasto global (NBR 6123, 6.3, Figura 4) contra o prédio de J. M. de Araújo, <i>Projeto
/// Estrutural de Edifícios de Concreto Armado</i>, 4. ed., Editora Dunas, 2021, cap. 6 (p. 117 a 125): planta 11,23 × 17,15 m,
/// lajes a cada 2,80 m, V0 = 45 m/s, S1 = S3 = 1, categoria IV, classe B, baixa turbulência; Ca = 1,33 com o vento em x
/// (ℓ1 = 17,15 m) e 1,10 em y (ℓ1 = 11,23 m). O livro dá a força de cada nível com q na cota da laje sobre a faixa de 2,80 m
/// abaixo dela; sem o Ca informado, o gerador lê a Figura 4 digitalizada (<see cref="BuildingDrag"/>); o Reação integra q(z) na faixa, por isso cada faixa fica um pouco abaixo, menos a de baixo, porque a
/// edição de 2023 não deixa o S2 cair abaixo de 5 m. Excentricidade de 0,075 da largura (6.1.4).
/// </summary>
public class WindGlobalDragOptionTests
{
    // Níveis 1 a 8 (o 9º soma platibanda e reservatório, fora do modelo), kN.
    private static readonly double[] BookX = [40.18, 47.68, 52.73, 56.64, 59.87, 62.66, 65.11, 67.32];
    private static readonly double[] BookY = [21.78, 25.84, 28.57, 30.69, 32.45, 33.96, 35.29, 36.48];

    private static (StructuralModel Model, WindGeneration Wind) Run(bool eccentric = false, WindGlobalDrag? drag = null)
    {
        // Fachadas de 2,80 m a partir de 0,05 m, como as faixas do livro (laje 1 em 2,85 m); sem a cobertura.
        var b = WindStoreyTests.Building([(0, 0), (11.23, 0), (11.23, 17.15), (0, 17.15)], 9, 2.8, 4);
        var m = new StructuralModel();
        foreach (var p in b.LoadPanels.Where(p => p.Outline.Any(v => v.Z < 25.2 - 1e-6)))
            m.SetLoadPanel(new LoadPanel(p.Id, [.. p.Outline.Select(v => v with { Z = v.Z + 0.05 })]));
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 45, 1, TerrainCategory.IV, BuildingClass.B, 3, [0.0], [0, 90],
            eccentric: eccentric, globalDrag: drag ?? new WindGlobalDrag(1.33, 1.10));
        return (m, g);
    }

    private static double[] PerLevel(StructuralModel m, LoadCase c, bool alongY)
    {
        var per = new double[9];
        foreach (var l in c.PanelLoads)
        {
            var o = m.FindLoadPanel(l.Panel)!.Outline;
            var f = PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o));
            per[(int)Math.Floor((o.Min(v => v.Z) - 0.05) / 2.8 + 1e-6)] += alongY ? f.Y : f.X;
        }
        return per;
    }

    [Fact]
    public void Storey_forces_follow_the_book()
    {
        var (m, g) = Run();
        foreach (var (dir, book, alongY) in new[] { (0.0, BookX, false), (90.0, BookY, true) })
        {
            var got = PerLevel(m, g.Cases.Single(c => c.Direction == dir).Case, alongY);
            for (var k = 0; k < 8; k++)
            {
                // q ∝ z^0,25 (S2 da categoria IV, classe B) médio na faixa [z − 2,8; z] contra q na laje. A edição de 2023 para o
                // S2 em 5 m (5.3.3); o livro segue a fórmula até a laje do 1º nível (2,85 m), por isso a faixa de baixo fica 15 % acima.
                var top = 2.85 + 2.8 * k;
                var ratio = Enumerable.Range(0, 200).Average(i => Math.Pow(Math.Max(5, top - 2.8 + 2.8 * (i + 0.5) / 200) / top, 0.25));
                Assert.Equal(book[k] * ratio, got[k], 0.01 * book[k]);
            }
        }
        Assert.Contains(g.Warnings, w => w.Contains("Força de arrasto global", StringComparison.Ordinal));
        // Só a fachada de barlavento carrega; a de sotavento e as laterais ficam sem pressão.
        var x = g.Cases.Single(c => c.Direction == 0).Case;
        Assert.All(x.PanelLoads.Where(l => m.FindLoadPanel(l.Panel)!.Outline.All(v => v.X > 11)), l => Assert.Equal(0, l.Value, 9));
    }

    [Fact]
    public void Eccentricity_is_the_book_one()
    {
        var (m, g) = Run(eccentric: true);
        var center = new Vector3(11.23 / 2, 17.15 / 2, 0);
        foreach (var (dir, e) in new[] { (0.0, 0.075 * 17.15), (90.0, 0.075 * 11.23) })   // ±1,29 m e ±0,84 m
            foreach (var c in g.Cases.Where(c => c.Direction == dir))
            {
                var (f, mz) = WindStoreyTests.Resultant(m, c.Case, center);
                Assert.Equal(e, Math.Abs(mz / f.Length), 0.02);
            }
    }

    [Fact]
    public void Faces_and_drag_differ_as_the_norm_says()
    {
        // Com as faces (Ce de barlavento e sotavento da Tabela 6) a soma passa do Ca global nas duas direções.
        var (m, g) = Run();
        var faces = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 45, 1, TerrainCategory.IV, BuildingClass.B, 3, [0.0], [0, 90]);
        foreach (var dir in new[] { 0.0, 90 })
        {
            var drag = WindStoreyTests.Resultant(m, g.Cases.Single(c => c.Direction == dir).Case, Vector3.Zero).F.Length;
            var face = WindStoreyTests.Resultant(m, faces.Cases.Single(c => c.Direction == dir).Case, Vector3.Zero).F.Length;
            Assert.True(face > drag, $"{dir}°: faces {face:0.0} kN, arrasto {drag:0.0} kN");
        }
    }

    [Fact]
    public void Ca_from_figure_4_when_not_given()
    {
        // Sem o reservatório, h = 25,2 m (o livro usa 30,95 m até o topo dele): Ca da figura para esta altura.
        var (m, given) = Run();
        var (_, figure) = Run(drag: new WindGlobalDrag(HighTurbulence: true));
        foreach (var (dir, ratio, slender, book) in new[] { (0.0, 17.15 / 11.23, 25.2 / 17.15, 1.33), (90.0, 11.23 / 17.15, 25.2 / 11.23, 1.10) })
        {
            var ca = Math.Round(BuildingDrag.LowTurbulence(ratio, slender), 2);
            var f = WindStoreyTests.Resultant(m, figure.Cases.Single(c => c.Direction == dir).Case, Vector3.Zero).F.Length;
            var g = WindStoreyTests.Resultant(m, given.Cases.Single(c => c.Direction == dir).Case, Vector3.Zero).F.Length;
            Assert.Equal(ca / book, f / g, 1e-6);
        }
        Assert.Contains(figure.Warnings, w => w.Contains("pela Figura 4", StringComparison.Ordinal) && w.Contains("Figura 5 ainda não", StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_bad_input()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(drag: new WindGlobalDrag(0, 1.1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(drag: new WindGlobalDrag(AlongY: -1)));
        var l = WindStoreyTests.Building([(0, 0), (20, 0), (20, 8), (8, 8), (8, 20), (0, 20)], 3, 3, 4);
        Assert.Throws<ArgumentException>(() => WindCaseGenerator.Generate(l, Nbr6123.Edition2023, 45, 1, TerrainCategory.IV,
            BuildingClass.B, 3, [0.0], [0, 90], globalDrag: new WindGlobalDrag(1.3, 1.3)));
    }

    [Fact]
    public void Option_saved_in_the_file_reaches_the_generator()
    {
        var (m, direct) = Run();
        m.Wind = new WindSettings
        {
            V0 = 45, Category = "IV", BuildingClass = "B", S3Group = 3, Cpi = [0.0], Directions = [0, 90],
            GlobalDrag = new WindGlobalDrag(1.33, 1.10),
        };
        var saved = WindCaseGenerator.Generate(m);
        Assert.Equal(direct.Cases.Count, saved.Cases.Count);
        for (var i = 0; i < direct.Cases.Count; i++)
            Assert.Equal(PerLevel(m, direct.Cases[i].Case, i == 1), PerLevel(m, saved.Cases[i].Case, i == 1));

        // Sem o campo, pelas faces (o padrão): a resultante em x muda.
        m.Wind = m.Wind with { GlobalDrag = null };
        var faces = WindCaseGenerator.Generate(m);
        Assert.NotEqual(PerLevel(m, saved.Cases[0].Case, false).Sum(), PerLevel(m, faces.Cases[0].Case, false).Sum(), 1);
    }
}
