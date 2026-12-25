using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio de aço de acesso aberto refeito no Reação: W. G. F. da Silva, "Dimensionamento de um edifício de dois
/// pavimentos segundo a NBR 8800:2008", monografia de especialização, UFMG, 2011 (repositorio.ufmg.br). Pórtico interno
/// de 12 m, piso a 3,2 m, topo do pilar a 6,5 m, bases engastadas e tesoura treliçada a 20°. Diferenças aceitas e a causa
/// de cada uma: seção "Projetos completos de acesso aberto" de docs/validacao.md.
/// </summary>
public sealed class OpenAccessSteelBuildingTests
{
    // Seções do pré-dimensionamento (item 4): pilar W 250 x 62 e viga PS 550 x 64, com a área de cisalhamento da alma.
    // São elas, e não as finais, que reproduzem os esforços da monografia.
    private static readonly Section Column = Section.Plane("W 250 x 62", 79.6e-4, 8728e-8, 21.9e-4);
    private static readonly Section Beam = Section.Plane("PS 550 x 64", 80.95e-4, 42556e-8, 34.6e-4);
    private static readonly Material Steel = new("Aço 0,8 E", 160e6, 0, 160e6 / 2.6);

    // Barras 1 e 2 pilares do térreo, 3 e 4 os de cima (30 e 40 acima da cota 4,7 m, onde o vento muda), 5 a 8 viga,
    // 9 a 21 tesoura; nós 3 e 7 no piso, 8 e 12 no topo dos pilares, 5 no meio da viga.
    private static StructuralModel Frame(double cp, double sc, double wind, double notionalRoof, double notionalFloor, bool braced)
    {
        var m = StructuralModel.Plane();
        var rise = 6 * Math.Tan(20 * Math.PI / 180);
        (double X, double Z)[] at = [(0, 0), (12, 0), (0, 3.2), (3, 3.2), (6, 3.2), (9, 3.2), (12, 3.2), (0, 6.5), (3, 6.5), (6, 6.5), (9, 6.5), (12, 6.5),
            (3, 6.5 + rise / 2), (6, 6.5 + rise), (9, 6.5 + rise / 2), (0, 4.7), (12, 4.7)];
        var n = at.Select((p, i) => m.AddPlaneNode(i + 1, p.X, p.Z)).ToArray();
        m.AddSupport(Support.Fixed(n[0]));
        m.AddSupport(Support.Fixed(n[1]));
        if (braced)
            foreach (var i in new[] { 7, 12 })
                m.AddSupport(new Support(n[i - 1], [true, true, false, true, false, true]));
        void Bar(int id, int a, int b, Section s, bool pinned = false) => m.AddMember(new Member(id, n[a - 1], n[b - 1], s, Steel)
            { ConnectionAtEnd = pinned ? EndConnection.Pinned : EndConnection.Rigid });
        Section Truss(double cm2) => Section.Plane(FormattableString.Invariant($"2L {cm2}"), cm2 * 1e-4, 1e-10);
        Bar(1, 1, 3, Column); Bar(2, 2, 7, Column); Bar(3, 3, 16, Column); Bar(30, 16, 8, Column, true); Bar(4, 7, 17, Column); Bar(40, 17, 12, Column, true);
        Bar(5, 3, 4, Beam); Bar(6, 4, 5, Beam); Bar(7, 5, 6, Beam); Bar(8, 6, 7, Beam);
        var (post, diagonal, top) = (Truss(4.63), Truss(5.42), Truss(18.75));
        for (var i = 0; i < 4; i++)
            Bar(9 + i, 8 + i, 9 + i, post);
        Bar(13, 8, 13, top); Bar(14, 13, 14, top); Bar(15, 14, 15, top); Bar(16, 15, 12, top);
        Bar(17, 9, 13, post); Bar(18, 9, 14, diagonal); Bar(19, 10, 14, post); Bar(20, 11, 14, diagonal); Bar(21, 11, 15, post);

        // Cargas adotadas (item 3.2), kN por nó e kN/m nos pilares.
        var c = m.AddLoadCase(new LoadCase("C"));
        void Force(double x, double z, params int[] nodes)
        {
            foreach (var i in nodes)
                c.Add(new NodalLoad(n[i - 1], Fx: x, Fz: z));
        }

        Force(0, -76.97 * cp - 31.5 * sc, 3, 7);
        Force(0, -74.97 * cp - 63 * sc, 4, 5, 6);
        Force(0, -8.42 * cp - 2.63 * sc, 8, 12);
        Force(0, -4.2 * cp, 9, 10, 11);
        Force(0, -5.04 * cp - 5.25 * sc, 13, 14, 15);
        Force(-1.53 * wind + notionalRoof, 4.22 * wind, 8);
        Force(-3.06 * wind, 8.44 * wind, 13);
        Force(-0.34 * wind, 7.49 * wind, 14);
        Force(2.38 * wind, 6.54 * wind, 15);
        Force(1.19 * wind, 3.27 * wind, 12);
        Force(notionalFloor, 0, 3);
        foreach (var (id, q) in new[] { (1, 1.29), (3, 1.29), (30, 1.56), (2, 2.06), (4, 2.06), (40, 2.50) })
            if (wind != 0)
                c.Add(new MemberUniformLoad(m.GetMember(id), LoadDirection.GlobalX, q * wind));
        return m;
    }

    private static AnalysisResult Linear(StructuralModel m) => LinearStaticAnalysis.Run(m, m.LoadCases[0]);

    private static double[] Moments(StructuralModel m, AnalysisResult r)
    {
        double At(int id, bool end) => Math.Abs(r.InternalForcesAt(id, end ? m.GetMember(id).Length : 0).My);
        return [At(1, false), At(1, true), At(2, false), At(2, true), At(3, false), At(4, false), At(8, true), At(6, true)];
    }

    [Theory]
    // Combinação (CP, SC, vento, forças nocionais) e, da tabela 6.1.1: M na base e no piso dos pilares 1 e 2, no pé dos
    // pilares 3 e 4, na ponta e no meio da viga; N dos pilares 1 e 2.
    [InlineData(1.4, 0, 0.84, 0, 0, new[] { 70.78, 158.88, 75.14, 157.63, 119.63, 123.95, 281.58, 349.70 }, 282.85, 284.75)] // C3
    [InlineData(1.4, 1.4, 0.84, 0, 0, new[] { 131.05, 291.34, 137.13, 291.52, 222.04, 226.10, 517.61, 643.45 }, 473.86, 475.96)] // C4
    [InlineData(1.4, 0, 0, 0.19, 1.59, new[] { 71.26, 156.69, 73.67, 159.16, 123.94, 121.40, 280.53, 349.16 }, 296.40, 296.38)] // C5
    [InlineData(1.4, 1.4, 0, 0.28, 2.65, new[] { 131.47, 289.10, 135.66, 293.01, 226.38, 223.56, 516.57, 642.92 }, 487.40, 487.58)] // C6
    [InlineData(1, 0, 0.84, 0, 0, new[] { 50.40, 114.09, 54.09, 112.17, 84.23, 89.26, 201.43, 249.95 }, 198.17, 200.08)] // C9
    public void Esforcos_do_portico_travado(double cp, double sc, double wind, double roof, double floor, double[] moments, double n1, double n2)
    {
        var m = Frame(cp, sc, wind, roof, floor, braced: true);
        var r = Linear(m);
        var got = Moments(m, r);
        // Média abaixo de 2 %; pior caso 4,1 % no pé do pilar 3 com pouca carga (C9), pela rigidez da tesoura, não publicada.
        for (var i = 0; i < 8; i++)
            Assert.Equal(1, got[i] / moments[i], 0.045);
        Assert.InRange(got.Select((g, i) => Math.Abs(g / moments[i] - 1)).Average(), 0, 0.02);
        Assert.Equal(1, -r.InternalForcesAt(1, 0).N / n1, 0.005);
        Assert.Equal(1, -r.InternalForcesAt(2, 0).N / n2, 0.005);
    }

    [Theory]
    // Tabela 6.1.6, tesoura: banzo superior, montante e diagonal em C5 e C6 (isostáticos: não dependem da rigidez).
    [InlineData(1.4, 0, 0.19, 1.59, 56.82, 7.06, 22.01)]
    [InlineData(1.4, 1.4, 0.28, 2.65, 89.11, 14.41, 34.51)]
    public void Tesoura(double cp, double sc, double roof, double floor, double top, double post, double diagonal)
    {
        var r = Linear(Frame(cp, sc, 0, roof, floor, braced: true));
        Assert.Equal(1, -r.InternalForcesAt(14, 0).N / top, 0.002);
        Assert.Equal(1, -r.InternalForcesAt(17, 0).N / post, 0.002);
        Assert.Equal(1, r.InternalForcesAt(18, 0).N / diagonal, 0.002);
    }

    [Fact]
    public void Segunda_ordem_da_combinacao_que_governa()
    {
        // C6 pelo MAES (6.1.6): 288,58 e 293,57 no topo dos pilares, 522,01 e 650,12 na viga. P-Delta a menos de 0,5 %.
        var m = Frame(1.4, 1.4, 0, 0.28, 2.65, braced: false);
        var got = Moments(m, PDeltaAnalysis.Run(m, m.LoadCases[0]));
        Assert.Equal(1, got[1] / 288.58, 0.005);
        Assert.Equal(1, got[3] / 293.57, 0.005);
        Assert.Equal(1, got[6] / 522.01, 0.005);
        Assert.Equal(1, got[7] / 650.12, 0.005);
    }

    [Fact]
    public void C10_da_monografia_repete_a_normal_de_C4()
    {
        // A monografia dá em C10 (1,4 CP + 0,98 SC + 1,4 vento) a mesma normal de C4, 473,86 kN; o equilíbrio dá 408.
        var r = Linear(Frame(1.4, 0.98, 1.4, 0, 0, braced: true));
        Assert.Equal(408, -r.InternalForcesAt(1, 0).N, 2.0);
    }

    private static MemberCheckResult Check(Section section, double fy, double length, double axial, double startMoment, double endMoment, MemberDesign design)
    {
        var m = StructuralModel.Plane();
        var steel = new Material("Aço", 200e6, 78.5, 200e6 / 2.6) { Fy = fy, Fu = 450_000, Kind = MaterialKind.Steel };
        var (a, b) = (m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, length, 0));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(new Support(b, [false, true, true, true, false, true]));
        m.AddMember(new Member(1, a, b, section, steel) { Design = design });
        var c = m.AddLoadCase(new LoadCase("C"));
        c.Add(new NodalLoad(b, Fx: -axial, My: endMoment));
        c.Add(new NodalLoad(a, My: -startMoment));
        m.AddCombination(new LoadCombination("ELU", [(c, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var token = TestContext.Current.CancellationToken;
        return new SteelMemberDesigner().Check(m, new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 0, token)), cancellationToken: token).Single();
    }

    private static MemberCheck Of(MemberCheckResult r, string id) => r.Checks.Single(c => c.Id == id);

    [Fact]
    public void Pilar_a_monografia_dobra_a_compressao_e_aplica_Cb_na_flambagem_da_mesa()
    {
        // Pilar W 310 x 79 (item 10.1), N = 487,72 kN, M = 288,58 kN·m, Kx = 2,1, Lb = 3,3 m.
        var brace = new FlangeBracing { UnbracedLength = 3.3 };
        var r = Check(ProfileCatalogs.FindAll("HP 310 x 79,0").First().ToCoreSection(), 350_000, 3.2, 487.72, 131.43, -288.58, new MemberDesign
        {
            Role = MemberRole.Column,
            BucklingY = BucklingAxis.WithLength(2.1 * 3.3),
            BucklingZ = BucklingAxis.WithLength(3.3),
            LateralBuckling = new LateralBuckling { Top = brace, Bottom = brace },
        });
        // Monografia: N_c,Rd = 543,9 tf (5334 kN) no eixo fraco e 507,1 no forte, com fator Q = 2,00. Q não passa de 1: sem ele,
        // 507,1 / 2 = 2486 kN, contra 2557 aqui (área do catálogo 2 % maior e E = 200 GPa).
        Assert.Equal(2557, Of(r, "nbr8800.compressao").Trail.Value, 2.0);
        // M_Rd: 38,3 tf·m (376 kN·m) na monografia, que multiplica a FLM por C_b = 2,36; C_b só entra na FLT. Aqui 338,2.
        var bending = Of(r, "nbr8800.flexao.x").Trail;
        Assert.Equal(338.2, bending.Value, 0.2);
        Assert.Equal(bending.Value, bending.Steps.Single(s => s.Id == "nbr8800.flexao.flm").Value, 1e-9);
        // Interação: 0,81 na monografia, 0,95 aqui. O pilar ainda passa.
        Assert.Equal(0.949, Of(r, "nbr8800.interacao").Utilization, 0.002);
    }

    [Theory]
    // Banzo superior e montante (itens 8.1 e 8.2): N_c,x,Rd em kgf, dupla cantoneira A36 com 6 mm entre elas.
    [InlineData("L 63,50 x 7,94", 3.19, 11058.9, 89.11)]
    [InlineData("L 38,10 x 3,17", 2.18, 2138.9, 14.41)]
    public void Cantoneiras_da_tesoura(string angle, double length, double expectedKgf, double axial)
    {
        var section = CompositeReferences.ToSection(new CompositeSection(ProfileCatalogs.FindAll(angle).First(), CompositeArrangement.DoubleTee,
            CompositeConnection.Welded, new CompositeData { Separation = 6 }));
        var r = Check(section, 250_000, length, axial, 0, 0, new MemberDesign { Role = MemberRole.Column });
        // A inércia do catálogo desconta os cantos arredondados: até 1,6 % a menos.
        Assert.Equal(1, Of(r, "nbr8800.compressao").Trail.Value / (expectedKgf * 9.80665e-3), 0.02);
        // A monografia usa 300 como limite de esbeltez da barra comprimida; o da NBR 8800 é 200 (5.3.4.1). Passa mesmo assim.
        Assert.InRange(Of(r, "nbr8800.esbeltez").Utilization, 0.8, 1);
    }
}
