using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver.Tests;
using ShellForces = Reacao.Solver.ShellForces;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos resolvidos de J. M. de Araújo (NBR 6118:2014): <i>Curso de Concreto Armado</i>, 4. ed., Editora Dunas, 2014, vol. 1 e 2,
/// e <i>Programas para Dimensionamento e Verificação de Concreto Armado</i>, 1. ed., Editora Dunas, 2018. O livro usa Es = 200 GPa
/// no aço da armadura; a NBR 6118 (8.3.5) e o Reação, 210 GPa.
/// </summary>
public sealed class CursoAraujoTests(ITestOutputHelper output)
{
    private void Near(string item, double book, double actual, double relative = 0.01, double absolute = 0)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= Math.Max(absolute, relative * Math.Abs(book)), $"{item}: livro {book}, Reação {actual}");
    }

    /// <summary>Programas, tabelas 2.6.1 (p. 27) e 3.6.1 (p. 50): 15 × 40 e T 60 × 9 × 12 × 40, d = 36 e d' = 4 cm.</summary>
    [Fact]
    public void Flexao_simples()
    {
        foreach (var (mk, fck, a, a2) in new[] { (30.0, 20.0, 2.98, 0.0), (70, 20, 7.46, 2.04), (70, 40, 7.10, 0), (70, 70, 6.74, 0) })
        {
            var r = RectangularBeamFlexure.Design(0.15, 0.40, 0.36, 0.04, 1.4 * mk, new(fck));
            Near($"Retangular, Mk {mk}, C{fck}: As", a, r.As * 1e4, 0.02);
            Near($"Retangular, Mk {mk}, C{fck}: As'", a2, r.AsCompression * 1e4, 0.01);
        }

        foreach (var (mk, fck, a, a2) in new[] { (107.14, 20.0, 10.50, 0.0), (178.57, 20, 18.49, 2.09), (178.57, 40, 17.20, 0), (178.57, 70, 16.71, 0) })
        {
            var r = TeeBeamFlexure.Design(0.60, 0.09, 0.12, 0.40, 0.36, 0.04, 1.4 * mk, new(fck));
            Near($"T, Mk {mk}, C{fck}: As", a, r.As * 1e4, 0.02);
            Near($"T, Mk {mk}, C{fck}: As'", a2, r.AsCompression * 1e4, 0.01);
        }
    }

    // Camadas dadas pela distância à face comprimida (de cima), duas barras por camada.
    private static double Ruin(double fck, double b, double h, double nd, params (double D, double As)[] layers)
    {
        var bars = layers.SelectMany(l => new[] { -1, 1 }.Select(s => new ReinforcingBar(s * (b / 2 - 0.04), h / 2 - l.D, l.As * 1e-4 / 2))).ToList();
        var section = new RectangularColumnSection(b, h, bars, new(fck), fibers: 200);
        return Math.Abs(section.Resistance(nd, Math.PI / 2)!.Value.Mx);
    }

    /// <summary>Programas, tabelas 4.6.1 (p. 70), 6.6.1 (p. 113) e 7.6.1 (p. 141): momento de ruína com a armadura do livro.</summary>
    [Fact]
    public void Momento_de_ruina()
    {
        Near("Flexão, 4 camadas: Md", 129.14, Ruin(20, 0.15, 0.40, 0, (0.36, 6.03), (0.32, 4.02), (0.28, 4.02), (0.04, 4.02)), 0.02);
        Near("Flexão, 2 camadas: Md", 147.23, Ruin(20, 0.15, 0.40, 0, (0.36, 14.07), (0.04, 4.02)), 0.02);
        Near("Flexão, no centroide: Md", 125.54, Ruin(20, 0.15, 0.40, 0, (0.3257, 14.07), (0.04, 4.02)), 0.02);
        double[] fcks = [20, 30, 50, 70, 90];
        double[] a1 = [15.78, 10.63, 8.03, 7.43, 7.01], a2 = [25.17, 18.53, 10.93, 9.34, 8.50];
        double[] m1 = [146.09, 180.14, 197.33, 199.83, 202.64], m2 = [107.04, 133.20, 167.08, 176.20, 180.98];
        const double t = 0.32 / 3;
        static (double, double)[] Two(double a) => [(0.04, a / 2), (0.36, a / 2)];
        static (double, double)[] Four(double a) => [(0.04, a / 4), (0.04 + t, a / 4), (0.36 - t, a / 4), (0.36, a / 4)];
        // Acima de C40, a edição de 2023 reduz a tensão do concreto por ηc = (40/fck)^(1/3) (8.2.10.1), que o livro não tem.
        for (var i = 0; i < 5; i++)
        {
            var tol = fcks[i] > 40 ? 0.12 : 0.03;
            Near($"Pilar 1, C{fcks[i]}, As do livro: Md", 143.5, Ruin(fcks[i], 0.20, 0.40, 574, Two(a1[i])), tol);
            Near($"Pilar 2, C{fcks[i]}, As do livro: Md", 143.5, Ruin(fcks[i], 0.20, 0.40, 574, Four(a2[i])), tol);
            Near($"Verificação 1, C{fcks[i]}: Md", m1[i], Ruin(fcks[i], 0.20, 0.40, 560, Two(16)), tol);
            Near($"Verificação 2, C{fcks[i]}: Md", m2[i], Ruin(fcks[i], 0.20, 0.40, 560, Four(16)), tol);
        }
    }

    /// <summary>Programas, tabela 5.6.1 (p. 84): 12 × 40, d = 36 cm, estribos CA-60.</summary>
    [Fact]
    public void Cortante()
    {
        // Onde manda a mínima, o livro limita fywk a 500 MPa; 17.4.1.1.1 não limita, e com CA-60 a taxa cai a 5/6.
        double[][] book = [[1.06, 1.39, 1.68], [1.94, 1.39, 1.68], [2.93, 2.30, 1.74], [3.92, 3.29, 2.73]];
        for (var i = 0; i < 4; i++)
            for (var j = 0; j < 3; j++)
            {
                var r = BeamShear.ModelI(0.12, 0.36, 1.4 * (30 + 10 * i), new(20 + 10 * j), 600_000);
                Near($"Vk {30 + 10 * i}, C{20 + 10 * j}: Asw", book[i][j], Math.Max(r.Required, r.AswPerSMin * 6 / 5) * 1e4, 0.02);
            }
    }

    private sealed class Forces(params SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Beam(double b, double h, double length, double fck)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, length, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(b, h).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        return m;
    }

    /// <summary>
    /// Programas, 8.6 (p. 173 e 174): 25 × 40, C20, torção com cortante e flexão. O estribo soma AswV + 2·A90 (cortante sem
    /// armadura calculada) e a taxa mínima de 17.5.1.2 vale para a soma dos ramos, uma vez só.
    /// </summary>
    [Fact]
    public void Torcao_com_cortante()
    {
        const double td = 1.4 * 9.60, vd = 1.4 * 17.36;
        var c = new ConcreteDesignParameters(20);
        var t = BeamTorsion.Design(0.25, 0.40, 0.04, td, c);
        Near("Torção: A90 por ramo", 2.84, t.A90PerS * 1e4);
        Near("Torção: Asl", 2.78, t.Asl * 1e4);
        // Do modelo às barras; o cobrimento do critério muda Ae em relação ao livro.
        var forces = new Forces(new(0, 0, 0, vd, td, 0, 0), new(2.5, 0, 0, 0, td, 1.4 * 11.03, 0), new(5, 0, 0, -vd, td, 0, 0));
        var hoops = ConcreteMemberDesigner.DetailBeam(Beam(0.25, 0.40, 5, 20), 1, forces)!.Result.Checks.Single(k => k.Id == "ESTRIBOS");
        Near("Torção e cortante no detalhamento: Asw", 5.68, hoops.Required, 0.12);
    }

    /// <summary>Vol. 1, 7.10 (p. 248 e 249): laje de 10 cm sem armadura transversal.</summary>
    [Fact]
    public void Cortante_em_laje() =>
        Near("Laje h 10, C20: VRd1", 39.8, SlabShear.VRd1(1, 0.075, 0.001 * 0.075, new(20)), 0.02);

    /// <summary>Vol. 1, 8.7 (p. 278 a 282): viga biapoiada 20 × 55, C30, 3φ16, d = 50 cm.</summary>
    [Fact]
    public void Ancoragem()
    {
        var c = new ConcreteDesignParameters(30);
        Near("lb, φ16", 54, Anchorage.Basic(0.016, c) * 100, 0.015);
        Near("lb,nec no vão", 50, Anchorage.Necessary(0.016, c, 5.61, 6.03) * 100, 0.015);
        Near("lb,nec no apoio, reta", 26, Anchorage.Necessary(0.016, c, 1.93, 4.02) * 100, 0.015);
        Near("lb,nec no apoio, gancho", 18, Anchorage.Necessary(0.016, c, 1.93, 4.02, AnchorageEnd.Hook) * 100, 0.02);
        Near("lb, φ12,5, boa", 42, Anchorage.Basic(0.0125, c) * 100, 0.015);
        Near("lb, φ12,5, má", 60, Anchorage.Basic(0.0125, c, goodBond: false) * 100, 0.015);
        Near("lb, φ8, má", 38, Anchorage.Basic(0.008, c, goodBond: false) * 100, 0.02);
    }

    /// <summary>Vol. 2, 6.9 (p. 307 e 308) e 7.6 (p. 351): viga 15 × 50 de 5 m, C20, 2φ16 e 2φ6,3, 17 kN/m.</summary>
    [Fact]
    public void Flecha_e_fissura()
    {
        var c = new ConcreteDesignParameters(20);
        const double ma = 17 * 25 / 8.0;
        var s = BeamDeflection.Stiffness(0.15, 0.50, 0.46, 4.02e-4, ma, c, 21287e3, 0.62e-4, 0.04);
        Near("Mr", 20.63, s.Mr, 0.01);
        Near("I no estádio II", 52561, s.III * 1e8, 0.05);
        Near("I equivalente", 58631, s.EI / 21287e3 * 1e8, 0.05);
        var w0 = 5 / 384.0 * 17 * 625 / s.EI * 100;
        Near("Flecha inicial", 1.11, w0, 0.04);
        Near("Flecha total", 2.51, w0 * (1 + BeamDeflection.CreepFactor(1, 0.0009)), 0.04);
        var w = BeamCracking.Width(0.016, BeamCracking.SteelStress(0.15, 0.46, 4.02e-4, ma, 0.62e-4, 0.04), 4.02 / 240, c);
        Near("σs", 312.2, BeamCracking.SteelStress(0.15, 0.46, 4.02e-4, ma, 0.62e-4, 0.04) / 1000, 0.05);
        Near("w1", 0.38, w.W1 * 1000, 0.05);
        Near("w2", 0.25, w.W2 * 1000, 0.05);
    }

    private static readonly Material Slab = new("E 28800", 28800e3, 0, 28800e3 / 2.4);

    /// <summary>Vol. 2, tabela 3.8.3 (p. 151): duas lajes contínuas de h = 10 cm sobre apoios rígidos, 5 kN/m².</summary>
    [Theory]
    [InlineData(3.0, 1.62, 1.38, 1.62, 1.38, 3.78)]
    [InlineData(3.6, 1.59, 1.33, 1.87, 2.10, 4.14)]
    [InlineData(4.2, 1.57, 1.29, 1.88, 2.72, 4.38)]
    [InlineData(4.8, 1.56, 1.27, 1.86, 3.30, 4.54)]
    [InlineData(5.4, 1.55, 1.25, 1.78, 3.76, 4.64)]
    [InlineData(6.0, 1.55, 1.24, 1.69, 4.16, 4.70)]
    public void Laje_continua(double l2, double mx1, double my1, double mx2, double my2, double me)
    {
        var m = new StructuralModel();
        var mesh = PanelMesher.Rectilinear(m, [new(0, 0, 0), new(3 + l2, 0, 0), new(3 + l2, 3, 0), new(0, 3, 0)], 0.05, new PanelProperties(0.10, Slab),
            through: [new(3, 1.5, 0), new(1.5, 1.5, 0), new(3 + l2 / 2, 1.5, 0)]);
        bool Support1(Node n) => n.X < 1e-6 || n.X > 3 + l2 - 1e-6 || n.Y < 1e-6 || n.Y > 3 - 1e-6 || Math.Abs(n.X - 3) < 1e-6;
        foreach (var n in mesh.Nodes.Where(Support1))
            m.AddSupport(new Support(n, [n.X < 1e-6 && n.Y < 1e-6, n.Y < 1e-6, true, false, false, true]));
        var g = new LoadCase("p");
        foreach (var s in mesh.Shells) g.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, g);
        ShellForces At(double x, IEnumerable<ShellElement>? side = null) => r.ShellAtNode(mesh.Nodes.MinBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - 1.5))!.Id, side);
        var (f1, f2) = (At(1.5), At(3 + l2 / 2));
        Near($"lx2 {l2}: Mx1", mx1, f1.Mx, 0.04);
        Near($"lx2 {l2}: My1", my1, f1.My, 0.03);
        Near($"lx2 {l2}: Mx2", mx2, f2.Mx, 0.04);
        Near($"lx2 {l2}: My2", my2, f2.My, 0.03);
        Near($"lx2 {l2}: Me", me, -At(3, mesh.Shells.Where(s => s.Nodes.All(n => n.X <= 3 + 1e-6))).Mx, 0.05);
    }

    /// <summary>Vol. 2, fig. 3.8.9 (p. 148): laje em L de 6 × 6 m com aba de largura a, h = 10 cm, apoiada no contorno, 5 kN/m².</summary>
    [Theory]
    [InlineData(1, 6.03, 3.39)]
    [InlineData(2, 5.56, 3.30)]
    [InlineData(3, 5.49, 3.89)]
    [InlineData(4, 5.34, 5.34)]
    public void Laje_em_L(double a, double mx, double my)
    {
        var m = new StructuralModel();
        var mesh = PanelMesher.Rectilinear(m, [new(0, 0, 0), new(6, 0, 0), new(6, a, 0), new(4, a, 0), new(4, 6, 0), new(0, 6, 0)], 0.10, new PanelProperties(0.10, Slab));
        foreach (var n in mesh.Nodes.Where(n => n.X < 1e-6 || n.Y < 1e-6 || n.X > 6 - 1e-6 || n.Y > 6 - 1e-6 || Math.Abs(n.X - 4) < 1e-6 && n.Y > a - 1e-6 || Math.Abs(n.Y - a) < 1e-6 && n.X > 4 - 1e-6))
            m.AddSupport(new Support(n, [n.X < 1e-6 && n.Y < 1e-6, n.Y < 1e-6, true, false, false, true]));
        var g = new LoadCase("p");
        foreach (var s in mesh.Shells) g.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, g);
        var f = mesh.Nodes.Select(n => r.ShellAtNode(n.Id)).ToList();
        Near($"L, a = {a}: Mx", mx, f.Max(x => x.Mx), 0.08);
        Near($"L, a = {a}: My", my, f.Max(x => x.My), 0.08);
    }

    /// <summary>
    /// Vol. 2, tabela 3.8.7 (p. 159): duas lajes de 3 × 3 m com h = 10 cm sobre vigas de 10 cm de largura no plano médio da laje,
    /// pelo caminho do usuário: vigas e lajes no modelo, sem torção nas vigas.
    /// </summary>
    [Theory]
    [InlineData(0.30, 0.96, 1.92, 3.06)]
    [InlineData(0.40, 1.71, 1.82, 2.35)]
    [InlineData(0.50, 2.26, 1.79, 1.98)]
    [InlineData(0.60, 2.61, 1.77, 1.78)]
    public void Laje_sobre_vigas_flexiveis(double h, double me, double mx, double my)
    {
        var m = new StructuralModel();
        var n = new Node[3, 2];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 2; j++)
            {
                n[i, j] = m.AddNode(10 * i + j + 1, 3 * i, 3 * j, 0);
                m.AddSupport(new Support(n[i, j], [i == 0, j == 0 , true, false, false, true]));
            }

        var section = new RectangleSection(0.10, h).ToCoreSection();
        var id = 0;
        foreach (var (a, b) in new[] { (n[0, 0], n[1, 0]), (n[1, 0], n[2, 0]), (n[0, 1], n[1, 1]), (n[1, 1], n[2, 1]), (n[0, 0], n[0, 1]), (n[1, 0], n[1, 1]), (n[2, 0], n[2, 1]) })
            m.AddMember(new Member(++id, a, b, section, Slab) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithModifiers(new StiffnessModifiers(Torsion: 1e-4)));
        var g = new LoadCase("p") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        for (var i = 0; i < 2; i++)
        {
            m.SetPlate(new Plate(i + 1, [new(3 * i, 0, 0), new(3 * i + 3, 0, 0), new(3 * i + 3, 3, 0), new(3 * i, 3, 0)], 0.10, Slab, 0.15) { LocalAxisX = new Vector3(1, 0, 0) });
            g.Add(new PlatePressure(i + 1, -5));
        }

        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        var state = (Reacao.Solver.AnalysisResult)set.States.First(x => x.Name == "p").State!;
        var shells = set.Model!.Shells.Where(s => s.Nodes.All(k => k.X <= 3 + 1e-6)).ToList();
        ShellForces At(double x) => state.ShellAtNode(shells.SelectMany(s => s.Nodes).MinBy(k => Math.Abs(k.X - x) + Math.Abs(k.Y - 1.5))!.Id, shells);
        Near($"vigas h {h}: Me", me, -At(3).Mx, 0.05);
        Near($"vigas h {h}: Mx", mx, shells.Max(s => At(s.Nodes[0].X).Mx), 0.05);
        Near($"vigas h {h}: My", my, At(1.5).My, 0.05);
    }

    /// <summary>
    /// Vol. 2, 5.8 (p. 231 a 245): viga contínua 20 × 45 de 5 + 4 m, C30, CAA II, 20 kN/m, do modelo às barras.
    /// </summary>
    [Fact]
    public void Viga_continua_completa()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(i + 1, new[] { 0.0, 5, 9 }[i], 0, 0);
            m.AddSupport(new Support(m.GetNode(i + 1), [i == 0, true, true, true, false, true]));
        }

        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        for (var i = 1; i <= 2; i++)
        {
            m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), new RectangleSection(0.20, 0.45).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            g.Add(new MemberUniformLoad(m.GetMember(i), LoadDirection.GlobalZ, -20));
        }

        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("CF", [(g, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        var forces = new ResultDesignForces(set);
        // 14.6.6.1 a): 18,0 kN·m da análise contra 22,5 com o apoio interno engastado (tabela 5.8.2, p. 235).
        var (v1, v2) = (ConcreteMemberDesigner.DetailBeam(m, 1, forces)!, ConcreteMemberDesigner.DetailBeam(m, 2, forces)!);
        double Need(ConcreteBeamDetail d, string id) => d.Result.Checks.Single(k => k.Id == id).Required;
        Near("V1: As no vão", 3.23, Need(v1, "AS_INFERIOR"), 0.02);
        Near("V1: As no apoio", 4.47, Need(v1, "AS_SUPERIOR"), 0.02);
        Near("V2: As no vão, com o piso de 14.6.6.1", 1.84, Need(v2, "AS_INFERIOR"), 0.03);
        Near("V2: maior momento positivo de cálculo", 1.4 * 22.5, v2.Envelope.Max(p => p.MPositive), 0.01);
        Assert.Equal((3, 0.0125), (v1.Bottom.Count, v1.Bottom.Diameter));
        Assert.Equal((4, 0.0125), (v1.Top!.Count, v1.Top.Diameter));
        Assert.Equal((0.005, 0.16), (v1.Stirrups.Diameter, v1.Stirrups.Spacing));
        var notes = new ConcreteMemberDesigner().Check(m, forces).ToDictionary(r => r.MemberId, r => r.Notes.Any(n => n.Id == "MOMENTO_POSITIVO_MINIMO"));
        Assert.True(notes[2]);
        Assert.False(notes[1]);
    }

    /// <summary>
    /// Piso de 14.6.6.1 a) com o vão dividido por um nó e uma barra invertida: o mesmo q·ℓ²·9/128 do vão extremo com o apoio
    /// interno engastado. Com pilar num dos apoios do vão, o pórtico já traz a rigidez dele e nada muda.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Piso_do_momento_positivo(bool column)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new RectangleSection(0.20, 0.45).ToCoreSection();
        foreach (var (id, x) in new[] { (1, 0.0), (2, 6), (3, 8), (4, 10) }) m.AddNode(id, x, 0, 0);
        foreach (var id in new[] { 1, 2, 4 })
            if (!(column && id == 2)) m.AddSupport(new Support(m.GetNode(id), [id == 1, true, true, true, false, true]));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 2, 3), (3, 4, 3) })
        {
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), section, c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            g.Add(new MemberUniformLoad(m.GetMember(id), LoadDirection.GlobalZ, -20));
        }

        if (column)
        {
            m.AddNode(5, 6, 0, -3);
            m.AddSupport(Support.Fixed(m.GetNode(5)));
            m.AddMember(new Member(4, m.GetNode(5), m.GetNode(2), section, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        var forces = new ResultDesignForces(LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m)));
        var elastic = new[] { 2, 3 }.Max(id => forces.Stations(id, "ELU").Max(f => f.My));
        var design = new[] { 2, 3 }.Max(id => ConcreteMemberDesigner.DetailBeam(m, id, forces)!.Envelope.Max(p => p.MPositive));
        Near("Piso: maior positivo de cálculo", column ? elastic : 28 * 16 * 9 / 128.0, design, 0.01);
        Assert.True(elastic < 28 * 16 * 9 / 128.0);
    }
}
