using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver.Tests;

/// <summary>Flambagem do modelo inteiro com momento, cortante e torção das barras (flambagem lateral, torção e flexo-torção).</summary>
public class MemberMomentBucklingTests
{
    private static readonly Material Steel = new("aço", 29000, 0, 11150);
    private static readonly Section Plate = new("2×10", 20, 166.67, 6.67, 26.67);

    /// <summary>Barra em trechos, sobre o eixo x girado de <paramref name="turn"/> graus no plano xy; pontas em garfo ou em balanço.</summary>
    private static (StructuralModel Model, List<Node> Nodes, Vector3 Axis) Line(Section s, double length, int parts, bool cantilever = false, double turn = 0, Material? material = null)
    {
        var m = new StructuralModel();
        var axis = new Vector3(Math.Cos(turn * Math.PI / 180), Math.Sin(turn * Math.PI / 180), 0);
        var nodes = Enumerable.Range(0, parts + 1).Select(i => m.AddNode(i + 1, axis.X * length * i / parts, axis.Y * length * i / parts, 0)).ToList();
        for (var i = 0; i < parts; i++)
        {
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], s, material ?? Steel));
        }

        if (cantilever)
        {
            m.AddSupport(Support.Fixed(nodes[0]));
        }
        else if (turn == 0)
        {
            m.AddSupport(new Support(nodes[0], new[] { true, true, true, true, false, false }));
            m.AddSupport(new Support(nodes[^1], new[] { false, true, true, true, false, false }));
        }

        return (m, nodes, axis);
    }

    private static double Critical(StructuralModel m, LoadCase load) => BucklingAnalysis.Run(m, load).Modes.FirstOrDefault()?.Factor ?? double.NaN;

    private static LoadCase Ends(List<Node> n, double axial, double start, double end) =>
        new LoadCase("P").Add(new NodalLoad(n[^1], Fx: axial, My: -end)).Add(new NodalLoad(n[0], My: start));

    /// <summary>
    /// McGuire, Gallagher e Ziemian, Matrix Structural Analysis, 2ª ed.: 9.9 (p. 255, torção da cruciforme, N·r0²), 9.10 (p. 257, momento
    /// uniforme) e 9.12 (p. 261, viga-coluna sem empenamento), pelo modelo inteiro. O erro cai com o quadrado do número de barras.
    /// </summary>
    [Fact]
    public void McGuire_torcao_momento_uniforme_e_viga_coluna()
    {
        var (cross, a, _) = Line(new Section("cruciforme", 48, 1152, 1152, 16), 240, 4);
        TestModels.Near(3718, Critical(cross, new LoadCase("P").Add(new NodalLoad(a[^1], Fx: -1))), relative: 0.001);
        var (beam, b, _) = Line(Plate, 120, 16);
        TestModels.Near(6280, Critical(beam, Ends(b, 0, 1, 1)), relative: 0.002);
        var (column, c, _) = Line(new Section("W24×76", 22.4, 2100, 82.5, 2.68), 288, 16);
        TestModels.Near(147.7, Critical(column, Ends(c, -1, 0.034274 * 288, 0.034274 * 288)), relative: 0.001);
    }

    /// <summary>McGuire 9.11 (p. 259): balanço com carga na ponta, 267 kip com 4 elementos; igual com a barra girada na planta.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    public void McGuire_9_11_balanco(double turn)
    {
        var (m, n, _) = Line(Plate, 60, 16, cantilever: true, turn);
        TestModels.Near(267, Critical(m, new LoadCase("P").Add(new NodalLoad(n[^1], Fz: -1))), relative: 0.003);
    }

    /// <summary>
    /// Com empenamento: McGuire A.2 (p. 439-440, momento uniforme em dois perfis W) e A.3 (p. 440-441, viga-coluna com momentos
    /// iguais e numa ponta só).
    /// </summary>
    [Fact]
    public void McGuire_A_2_e_A_3_empenamento()
    {
        foreach (var (section, critical) in new[]
        {
            (new Section("W10×100", 29.4, 623, 207, 10.9, WarpingConstant: 5150), 12300.0), (new Section("W27×102", 30, 3620, 139, 5.29, WarpingConstant: 24000), 11100),
        })
        {
            var (m, n, _) = Line(section, 240, 16);
            TestModels.Near(critical, Critical(m, Ends(n, 0, 1, 1)), relative: 0.004);
        }

        foreach (var (other, critical) in new[] { (1.0, 170.0), (0, 225) })
        {
            var (m, n, _) = Line(new Section("W24×76", 22.4, 2100, 82.5, 2.68, WarpingConstant: 11100), 288, 16);
            TestModels.Near(critical, Critical(m, Ends(n, -1, 0.05 * other * 288, 0.05 * 288)), relative: 0.003);
        }
    }

    /// <summary>
    /// Eixo torcido com as pontas engastadas à flexão: T·L/EI = 8,987, raiz de tan(β/2) = β/2 (Timoshenko e Gere, Theory of
    /// Elastic Stability, 2ª ed., art. 2.21).
    /// </summary>
    [Fact]
    public void Eixo_torcido()
    {
        var (shaft, n, _) = Line(new Section("eixo", 1, 1, 1, 2), 100, 16, cantilever: true);
        shaft.AddSupport(new Support(n[^1], new[] { false, true, true, false, true, true }));
        TestModels.Near(8.987 * 29000 / 100, Critical(shaft, new LoadCase("T").Add(new NodalLoad(n[^1], Mx: 1))), relative: 0.001);
    }

    /// <summary>
    /// Altura da carga: o nó carregado ligado ao eixo da viga por trecho rígido transversal dá o mesmo que a flambagem lateral
    /// própria com <see cref="LateralBucklingOptions.LoadHeight"/>. Carga em cima desestabiliza, embaixo estabiliza.
    /// </summary>
    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Altura_da_carga(double height)
    {
        const int parts = 16;
        var (reference, n, _) = Line(Plate, 120, parts);
        var load = new LoadCase("P").Add(new NodalLoad(n[parts / 2], Fz: -1));
        var expected = LateralBucklingAnalysis.Run(reference.Members.ToList(), LinearStaticAnalysis.Run(reference, load), new LateralBucklingOptions { LoadHeight = height }).Factor;

        var m = new StructuralModel();
        var nodes = Enumerable.Range(0, parts + 1).Select(i => m.AddNode(i + 1, 120.0 * i / parts, 0, i == parts / 2 ? height : 0)).ToList();
        var down = new Vector3(0, 0, -height);
        for (var i = 0; i < parts; i++)
        {
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Plate, Steel)
            {
                OffsetAtStart = i == parts / 2 ? down : default, OffsetAtEnd = i + 1 == parts / 2 ? down : default,
            });
        }

        m.AddSupport(new Support(nodes[0], new[] { true, true, true, true, false, false }));
        m.AddSupport(new Support(nodes[^1], new[] { false, true, true, true, false, false }));
        TestModels.Near(expected, Critical(m, new LoadCase("P").Add(new NodalLoad(nodes[parts / 2], Fz: -1))), relative: 0.01);
    }

    /// <summary>
    /// Pórtico em ângulo reto de McGuire (A.1, p. 437-438: 1,093 N com a carga para cima), e com ela para baixo contra o caminho em grandes
    /// deslocamentos com desvio de 0,1%: barras em ângulo no mesmo nó se somam sem correção.
    /// </summary>
    [Fact]
    public void McGuire_A_1_portico_em_angulo_reto()
    {
        (StructuralModel, Node) Frame(int parts)
        {
            var m = new StructuralModel();
            var s = new Section("30×0,6", 18, 0.6 * 27000 / 12, 30 * 0.216 / 12, 30 * 0.216 / 3);
            var mat = new Material("chapa", 71240, 0, 71240 / 2.6);
            var n = Enumerable.Range(0, 2 * parts + 1).Select(i => m.AddNode(i + 1, 240.0 * Math.Max(0, i - parts) / parts, 0, 240.0 * Math.Min(i, parts) / parts)).ToList();
            for (var i = 0; i < 2 * parts; i++)
            {
                m.AddMember(new Member(i + 1, n[i], n[i + 1], s, mat));
            }

            m.AddSupport(Support.Fixed(n[0]));
            return (m, n[^1]);
        }

        var (frame, tip) = Frame(8);
        TestModels.Near(1.093, Critical(frame, new LoadCase("P").Add(new NodalLoad(tip, Fz: 1))), relative: 0.004);
        var down = Critical(frame, new LoadCase("P").Add(new NodalLoad(tip, Fz: -1)));
        var (coarse, end) = Frame(4);
        var path = LargeDisplacementAnalysis.RunArcLength(coarse, new LoadCase("P").Add(new NodalLoad(end, Fy: 0.001, Fz: -1)),
            new ArcLengthOptions { InitialLoadFactor = 0.1, MaxLoadFactor = 5, MaxSteps = 80, Stop = q => Math.Abs(q.Displacements[end.Id].Uy) > 15 }, memberDivisions: 2);
        TestModels.Near(down, path[^1].LoadFactor, relative: 0.03);
    }

    /// <summary>
    /// Pórtico de duas colunas e viga com carga no meio, livre fora do plano: o fator do modelo inteiro contra a carga em que o
    /// caminho em grandes deslocamentos, com desvio pequeno, perde a rigidez lateral.
    /// </summary>
    [Fact]
    public void Portico_contra_grandes_deslocamentos()
    {
        const int parts = 6;
        var m = new StructuralModel();
        var s = new Section("20×1", 20, 1 * 8000 / 12.0, 20 / 12.0, 20 / 3.0);
        var points = new List<(double X, double Z)>();
        for (var i = 0; i <= 3 * parts; i++)
        {
            points.Add(i <= parts ? (0, 150.0 * i / parts) : i <= 2 * parts ? (200.0 * (i - parts) / parts, 150) : (200, 150.0 * (3 * parts - i) / parts));
        }

        var n = points.Select((q, i) => m.AddNode(i + 1, q.X, 0, q.Z)).ToList();
        for (var i = 0; i < 3 * parts; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[i + 1], s, Steel));
        }

        m.AddSupport(Support.Fixed(n[0]));
        m.AddSupport(Support.Fixed(n[^1]));
        var middle = n[parts + parts / 2];
        var critical = Critical(m, new LoadCase("P").Add(new NodalLoad(middle, Fz: -1)));
        var path = LargeDisplacementAnalysis.RunArcLength(m, new LoadCase("P").Add(new NodalLoad(middle, Fy: 0.001, Fz: -1)),
            new ArcLengthOptions { InitialLoadFactor = critical / 10, MaxLoadFactor = 5 * critical, MaxSteps = 80, Stop = q => Math.Abs(q.Displacements[middle.Id].Uy) > 5 });
        TestModels.Near(critical, path[^1].LoadFactor, relative: 0.04);
    }

    /// <summary>Só o normal (comparação com o OpenSees): a cruciforme volta a dar Euler, π²·E·I/L², sem a torção.</summary>
    [Fact]
    public void So_o_normal_nao_ve_a_torcao()
    {
        var (m, n, _) = Line(new Section("cruciforme", 48, 1152, 1152, 16), 240, 4);
        var load = new LoadCase("P").Add(new NodalLoad(n[^1], Fx: -1));
        TestModels.Near(Math.PI * Math.PI * 29000 * 1152 / (240.0 * 240), BucklingAnalysis.RunAxialOnly(m, load).Modes[0].Factor, relative: 0.001);
    }

    /// <summary>
    /// Conferência do primeiro fator por contagem de Sturm (McGuire, Gallagher e Ziemian, Matrix Structural Analysis,
    /// 2ª ed., cap. 12): K = diag(2, 6, 5) e G = diag(−1, −2, +1) têm fatores 2 e 3 (e −5, de tração, que não conta).
    /// Partindo do 3, a conferência acusa o 2; partindo do 2, não há menor.
    /// </summary>
    [Fact]
    public void Sturm_acusa_o_modo_que_a_busca_pulou()
    {
        var k = SparseMatrix.FromDense(new double[,] { { 2, 0, 0 }, { 0, 6, 0 }, { 0, 0, 5 } });
        var g = SparseMatrix.FromDense(new double[,] { { -1, 0, 0 }, { 0, -2, 0 }, { 0, 0, 1 } });
        Assert.True(BucklingAnalysis.HasLowerFactor(k, g, 3));
        Assert.False(BucklingAnalysis.HasLowerFactor(k, g, 2));
    }
}
