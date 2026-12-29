using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Stability;
using Reacao.Codes.Nbr;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exemplos resolvidos de R. C. Carvalho e L. M. Pinheiro, <i>Cálculo e detalhamento de estruturas usuais de concreto
/// armado</i>, vol. 2, 1. ed., PINI, 2009 (NBR 6118:2003): lajes lisas, vento e estabilidade, pilares, sapatas e blocos.
/// </summary>
public sealed class CarvalhoPinheiroTests(ITestOutputHelper output)
{
    private void Near(string item, double book, double actual, double relative = 0.02, double absolute = 0)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= Math.Max(absolute, relative * Math.Abs(book)), $"{item}: livro {book}, Reação {actual}");
    }

    private static readonly ConcreteDesignParameters C20 = new(20), C25 = new(25), C30 = new(30);

    // Seção b × h com n barras por camada, camadas igualmente espaçadas com d' da face; área total em cm².
    private static RectangularColumnSection Layers(double b, double h, int layers, int perLayer, double cover, double area, double fck = 20) =>
        new(b, h, (from i in Enumerable.Range(0, layers)
                   from j in Enumerable.Range(0, perLayer)
                   select new ReinforcingBar(-b / 2 + cover + j * (b - 2 * cover) / (perLayer - 1), -h / 2 + cover + i * (h - 2 * cover) / (layers - 1), area * 1e-4 / (layers * perLayer))).ToList(),
            new(fck), fibers: 200);

    // Área total (cm²) que leva o aproveitamento a 1.
    private static double Needed(Func<double, RectangularColumnSection> section, double nd, double mx, double my = 0)
    {
        var (lo, hi) = (0.0, 100.0);
        while (hi - lo > 1e-3)
        {
            var a = (lo + hi) / 2;
            if (section(a).Utilization(nd, mx, my) > 1) lo = a; else hi = a;
        }

        return hi;
    }

    private static double Value(MemberCheckResult r, string check, string symbol) =>
        r.Checks.Single(c => c.Id == check).Trail.Symbols.Single(x => x.Name == symbol).Value;

    private static IReadOnlyList<FoundationLoad> Loads(double n, double m = 0) => [new("ELS", false, n, m), new("ELU", true, 1.4 * n, 1.4 * m)];

    /// <summary>Ex. 1.1 e 1.2 (p. 46 a 69): nervuras de 9 cm a cada 45 (h = 25) e de 12 cm a cada 90 (h = 29), C20.</summary>
    [Fact]
    public void Nervura_flexao_e_cortante()
    {
        SlabSystem System(double s, double bw, double h, double hf) => new(SlabType.Ribbed) { RibSpacing = s, RibWidth = bw, TotalHeight = h, Topping = hf, Direction = new Vector3(1, 0, 0) };
        var one = System(0.45, 0.09, 0.25, 0.06);
        Near("Ex. 1.1: As por nervura", 1.76, 1e4 * SlabTypeDesign.RibFlexure(one, 0.224, 1.4 * 11.875, C20).AsRequired);
        var ei = BeamDeflection.TeeStiffness(0.45, 0.06, 0.09, 0.25, 0.224, 1.75e-4, 7.66, C20, 21_287e3, true).EI / 21_287e3;
        Near("Ex. 1.1: Ie permanente (10⁻⁴ m⁴)", 0.82, 1e4 * ei, 0.03);
        double Shear(SlabSystem s, double d, double steel, double bw) => 10 / SlabTypeDesign.RibShear(s, d, 10, steel, C20).Utilization / (bw * d);
        Near("Ex. 1.1: τRd1", 587, Shear(one, 0.224, 1.75e-4, 0.09));
        var two = System(0.90, 0.12, 0.29, 0.05);
        foreach (var (m, a) in new[] { (24.50, 3.25), (40.16, 5.44), (19.02, 2.51), (31.19, 4.18) })
            Near($"Ex. 1.2, M {m}: As por nervura", a, 1e4 * SlabTypeDesign.RibFlexure(two, 0.25, 1.4 * m, C20).AsRequired, 0.03);
    }

    /// <summary>
    /// Ex. 1.3 (p. 70 a 78): nervurada de 7,20 × 7,20 m apoiada no contorno, nervuras de 15 cm a cada 90, h = 37, mesa de 7 cm,
    /// 10 kN/m². O Reação segue a grelha, não a tabela de placa maciça (20,57 kN·m).
    /// </summary>
    [Fact]
    public void Nervurada_contra_grelha()
    {
        var m = new StructuralModel();
        var c20 = new Material("C20", 21_287e3, 0, 21_287e3 / 2.4);
        var g = new LoadCase("p") { Nature = LoadNature.Permanent };
        g.Add(new PlatePressure(1, -10));
        m.AddLoadCase(g);
        Vector3[] corners = [new(0, 0, 0), new(7.2, 0, 0), new(7.2, 7.2, 0), new(0, 7.2, 0)];
        for (var i = 0; i < 4; i++)
        {
            m.AddNode(i + 1, corners[i].X, corners[i].Y, 0);
            m.AddSupport(new Support(m.GetNode(i + 1), [corners[i].X == 0, corners[i].Y == 0, true, false, false, true]));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), new RectangleSection(0.20, 5).ToCoreSection(), c20) { Design = new MemberDesign { Role = MemberRole.Beam } }.WithModifiers(new StiffnessModifiers(Torsion: 1e-6)));
        m.SetPlate(new Plate(1, corners, 0.37, c20, 0.30) { LocalAxisX = new Vector3(1, 0, 0),
            System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.90, RibWidth = 0.15, TotalHeight = 0.37, Topping = 0.07, Direction = new Vector3(1, 0, 0) } });
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        var state = (Reacao.Solver.AnalysisResult)set.States.First(x => x.Name == "p").State!;
        var node = set.Model!.Shells.SelectMany(s => s.Nodes).MinBy(k => Math.Abs(k.X - 3.6) + Math.Abs(k.Y - 3.6))!;
        Near("Ex. 1.3: M por nervura", 31.7, 0.90 * state.ShellAtNode(node.Id).Mx, 0.1);
        Near("Ex. 1.3: flecha elástica (mm)", 6.38, -1000 * state.Displacement(node.Id).Uz, 0.1);
    }

    /// <summary>Ex. 2.4 (p. 132 a 134): armadura da laje lisa, d = 19,6 cm, h = 23,5 cm, C20.</summary>
    [Fact]
    public void Laje_lisa_armadura()
    {
        foreach (var (m, a) in new[] { (76.68, 14.5), (49.2, 8.8), (47.56, 8.5), (41, 7.2), (32, 5.6), (31.2, 5.4), (28, 4.8), (27.6, 4.7), (24.1, 4.1), (18.5, 3.1), (14, 2.4) })
            Near($"Laje lisa, M {m}: As", a, 1e4 * RectangularBeamFlexure.DesignSingly(1, 0.235, 0.196, 1.4 * m, C20).AsRequired, 0.02, 0.06);
    }

    /// <summary>Ex. 2.1 a 2.4 (p. 107 a 135): laje lisa de 28 × 28 m, 16 pilares a cada 8 m, balanços de 2 m, 9,2 kN/m², h = 22 cm.</summary>
    [Fact]
    public void Laje_lisa_reacoes()
    {
        var m = new StructuralModel();
        var cols = (from x in new[] { 2.0, 10, 18, 26 } from y in new[] { 2.0, 10, 18, 26 } select new Vector3(x, y, 0)).ToList();
        var mesh = PanelMesher.Rectilinear(m, [new(0, 0, 0), new(28, 0, 0), new(28, 28, 0), new(0, 28, 0)], 0.50, new PanelProperties(0.22, new Material("C20", 21_287e3, 0, 21_287e3 / 2.4)), through: [.. cols, new(14, 14, 0)]);
        Node At(double x, double y) => mesh.Nodes.MinBy(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y))!;
        foreach (var c in cols)
            m.AddSupport(new Support(At(c.X, c.Y), [c.X == 2, c.Y == 2 , true, false, false, c is { X: 2, Y: 2 }]));
        var g = new LoadCase("p");
        foreach (var s in mesh.Shells) g.Add(new Reacao.Core.Model.ShellPressure(s, -9.2, ShellLoadDirection.GlobalZ));
        var r = LinearStaticAnalysis.Run(m, g);
        foreach (var (id, x, y, book) in new[] { ("P1", 2, 2, 270.0), ("P2", 10, 2, 422), ("P5", 2, 10, 422), ("P6", 10, 10, 651) })
            Near($"Laje lisa, reação {id}", book, r.Reaction(At(x, y).Id).Fz, 0.05);
    }

    /// <summary>Ex. 2.7 (p. 167 a 170): pilar interno Ø 50, FSk = 651 kN, d = 19,6 cm, As = 20 cm²/m, C20.</summary>
    [Fact]
    public void Puncao_pilar_circular()
    {
        const double diameter = 0.50, d = 0.196, rho = 20e-4 / 0.235;
        // Quadrado de mesmo perímetro: u0 = πD e u' = π(D + 4d), os do círculo.
        var side = Math.PI * diameter / 4;
        var r = Punching.Interior(side, side, d, d, rho, rho, 1.4 * 651, C20, slabThickness: 0.235);
        Near("Punção Ø50: τSd em C", 2960, r.TauSdC);
        Near("Punção Ø50: τSd em C'", 1152, r.TauSdC1);
        Near("Punção Ø50: τRd1", 676, r.TauRd1);
        // O livro usa sr = 10 cm e estribos (fywd 328 MPa); o Reação, sr = 0,75·d.
        var fywd = Punching.Fywd(0.235, studs: false);
        Near("Punção Ø50: fywd dos estribos", 328, fywd / 1000);
        Near("Punção Ø50: Asw", 5.16, 1e4 * (r.TauSdC1 - 0.10 / 0.13 * r.TauRd1) * Math.PI * (diameter + 4 * d) * 0.10 / (1.5 * fywd));
    }

    /// <summary>
    /// O mesmo pilar Ø 50 pelo modelo inteiro: na laje, o contorno C é o círculo (u0 = πD) e C' o círculo de D + 4d, não os do
    /// quadrado de lado D, que tem 27 % a mais de perímetro.
    /// </summary>
    [Fact]
    public void Puncao_pilar_circular_no_modelo()
    {
        const double diameter = 0.50;
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(20).ToCoreMaterial();
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(8, 0, 0), new(8, 8, 0), new(0, 8, 0)], 0.235, concrete, 0.5) { LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -9.2));
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 8, 0), (3, 8, 8), (4, 0, 8) })
            m.AddSupport(new Support(m.AddNode(id, x, y, 0), [true, true, true, false, false, false]));
        var (foot, head) = (m.AddNode(11, 4, 4, -3), m.AddNode(10, 4, 4, 0));
        m.AddSupport(Support.Fixed(foot));
        m.AddMember(new Member(1, foot, head, new CircleSection(diameter).ToCoreSection(), concrete) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        var row = SlabChecks.PunchingChecks(m, LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m))).Single();
        Assert.Null(row.Error);
        // Carga centrada: τC/τC' = u'/u0 = (D + 4d)/D dá o d usado, e τC·π·D·d devolve a força.
        var d = (row.Result.TauSdC / row.Result.TauSdC1 - 1) * diameter / 4;
        Assert.InRange(d, 0.17, 0.22);
        Near("Ø50 no modelo: força pelo contorno C", row.Fsd, row.Result.TauSdC * Math.PI * diameter * d, 1e-3);
    }

    /// <summary>Ex. 2.8 (p. 170 a 173): pilar 30 × 20, F = 100 kN, M = 40 kN·m, d = 14 cm, φ 12,5 c/10, C30.</summary>
    [Fact]
    public void Puncao_com_momento()
    {
        const double d = 0.14, rho = 12.27e-4 / 0.14;
        Near("Punção com M: K", 0.65, Punching.K(1.5));
        Near("Punção com M: Wp em C'", 0.794, Punching.Wp(0.30, 0.20, d));
        Near("Punção com M: Wp em C", 0.105, Punching.Wp(0.30, 0.20, 0));
        var r = Punching.Interior(0.30, 0.20, d, d, rho, rho, 140, C30, msd1: 56);
        Near("Punção com M: τSd em C", 3476, r.TauSdC, 0.03);
        Near("Punção com M: τRd2", 5091, r.TauRd2);
        Near("Punção com M: τSd em C'", 689.8, r.TauSdC1);
        // O livro usa 1 + √(20/d) = 2,195; a norma de 2023 limita o fator a 2 (19.5.3.2).
        Near("Punção com M: τRd1 com o fator 2", 854 * 2 / 2.195, r.TauRd1);
    }

    /// <summary>Ex. 2.5 e 2.6 (p. 140 a 149): inércia fissurada e fluência da laje lisa, h = 23,5, d = 19,6, As 20 e As' 10 cm²/m.</summary>
    [Fact]
    public void Laje_lisa_rigidez_fissurada()
    {
        const double ec = 21_287e3;
        foreach (var (ma, ie) in new[] { (74.9, 4.74), (88.6, 4.57), (109.9, 4.44) })
            Near($"Laje lisa, Ma {ma}: Ie (10⁻⁴ m⁴)", ie, 1e4 * BeamDeflection.Stiffness(1, 0.235, 0.196, 20e-4, ma, C20, ec, 10e-4, 0.039).EI / ec, 0.03);
        // O livro põe uma semana (0,25 mês) direto na expressão da norma: 0,68·0,996^0,25·0,25^0,32.
        Near("Laje lisa: αf sem As'", 1.56, BeamDeflection.CreepFactor(0.25));
    }

    // Pórtico do sobrado: 3 pilares a cada 3,70 m, dois andares de 3,10 m, vigas 12 × 40.
    private static Reacao.Solver.AnalysisResult Frame(double side, double base0, double floor, double top)
    {
        var m = new StructuralModel(ModelSpace.PlaneXZ);
        var c = new Material("C20", 21_287e3, 0, 8_514e3);
        for (var i = 0; i < 3; i++)
        {
            m.AddSupport(Support.Fixed(m.AddPlaneNode(10 * i, 3.70 * i, 0)));
            for (var k = 1; k <= 2; k++)
            {
                m.AddPlaneNode(10 * i + k, 3.70 * i, 3.10 * k);
                m.AddMember(new Member(100 * (i + 1) + k, m.GetNode(10 * i + k - 1), m.GetNode(10 * i + k), Section.Plane("P", side * side, Math.Pow(side, 4) / 12), c));
                if (i > 0) m.AddMember(new Member(1000 + 10 * i + k, m.GetNode(10 * i - 10 + k), m.GetNode(10 * i + k), Section.Plane("V", 0.048, 6.4e-4), c));
            }
        }

        return LinearStaticAnalysis.Run(m, new LoadCase("vento").Add(new NodalLoad(m.GetNode(0), Fx: base0)).Add(new NodalLoad(m.GetNode(1), Fx: floor)).Add(new NodalLoad(m.GetNode(2), Fx: top)));
    }

    /// <summary>Ex. 3.1 a 3.3 (p. 187 a 209): pórtico e vento do sobrado, V0 = 40 m/s, categoria IV, classe A, 16,6 × 7,4 m.</summary>
    [Fact]
    public void Vento_no_sobrado()
    {
        var u = Frame(0.20, 0, 0, 100).Displacement(2).Ux;
        Near("Sobrado, F = 100 kN: deslocamento (cm)", 7.495, 100 * u);
        Near("Sobrado: I equivalente (10⁻³ m⁴)", 4.98, 1e3 * 100 * Math.Pow(6.2, 3) / 3 / 21_287e3 / u);
        foreach (var (z, s2, q) in new[] { (3.10, 0.75, 0.552), (6.20, 0.81, 0.644) })
        {
            var s = Nbr6123.Edition2023.S2(TerrainCategory.IV, BuildingClass.A, z).Value;
            // O livro extrapola o S2 abaixo de 5 m, onde a norma o mantém constante: a 3,10 m a pressão dele sai 10 % menor.
            Near($"Vento, z = {z}: S2", s2, s, z < 5 ? 0.06 : 0.02);
            Near($"Vento, z = {z}: q", q, 0.613e-3 * Math.Pow(40 * s, 2), z < 5 ? 0.12 : 0.03);
        }

        // Os momentos da fig. 3.15 somam, nos pilares do térreo, 74,8 kN·m; as forças dão (7,8 + 4,23)·3,10 = 37,3. O livro
        // resolveu o pórtico com o dobro das forças que indica.
        var r = Frame(0.19, 2 * 3.6, 2 * 7.8, 2 * 4.23);
        double M(int member, double at) => Math.Abs(r.InternalForcesAt(member, at).My);
        foreach (var (name, member, at, book) in new[] { ("P1 base", 101, 0, 12.7), ("P1 no piso, embaixo", 101, 3.1, 11.4), ("P1 no piso, em cima", 102, 0, 3.0), ("P1 topo", 102, 3.1, 3.9),
            ("P2 base", 201, 0, 13.7), ("P2 no piso, embaixo", 201, 3.1, 13.3), ("P2 no piso, em cima", 202, 0, 5.3), ("P2 topo", 202, 3.1, 5.5), ("viga do piso", 1011, 0, 14.3) })
            Near($"Pórtico com vento: {name}", book, M(member, at), 0.03, 0.35);
    }

    /// <summary>Ex. 3.6 a 3.8 (p. 220 a 239): α, γz e desaprumo do edifício de quatro pavimentos.</summary>
    [Fact]
    public void Estabilidade_global()
    {
        var a = GlobalStability.Alpha(6.2, 1957, 26.072e6 * 4 * 4.98e-3, 2, BracingSystem.Mixed);
        Near("Ex. 3.6: α", 0.38, a.Alpha);
        double[] book = [0.24, 0.94, 1.48, 1.86, 2.10], wind = [14.4, 16.3, 16.3, 16.9, 8.45], weight = [1451, 1451, 1451, 1451, 486];
        var m = new StructuralModel(ModelSpace.PlaneXZ);
        // O deslocamento do livro sai com 0,7·Eci (5600·√fck), e não com o Ecs que ele calcula; o 0,24 do 1º nível não segue os outros.
        var c = new Material("C20", 0.7 * 25_044e3, 0, 0.7 * 10_018e3);
        var load = new LoadCase("vento");
        for (var i = 0; i < 3; i++)
        {
            m.AddSupport(Support.Fixed(m.AddPlaneNode(10 * i, 3.70 * i, 0)));
            for (var k = 1; k <= 5; k++)
            {
                m.AddPlaneNode(10 * i + k, 3.70 * i, 3.10 * k);
                m.AddMember(new Member(100 * (i + 1) + k, m.GetNode(10 * i + k - 1), m.GetNode(10 * i + k), Section.Plane("P", 0.12, 3.6e-3), c));
                if (i > 0) m.AddMember(new Member(1000 + 10 * i + k, m.GetNode(10 * i - 10 + k), m.GetNode(10 * i + k), Section.Plane("V", 0.048, 6.4e-4), c));
                if (i == 0) load.Add(new NodalLoad(m.GetNode(k), Fx: wind[k - 1]));
            }
        }

        var r = LinearStaticAnalysis.Run(m, load);
        for (var k = 2; k <= 5; k++) Near($"Ex. 3.7: deslocamento do nível {k} (cm)", book[k - 1], 100 * r.Displacement(k).Ux, 0.03, 0.03);
        var z = GlobalStability.GammaZ([.. Enumerable.Range(0, 5).Select(k => new StoreyData(3.10 * (k + 1), 1.4 * weight[k], 4 * wind[k], book[k] / 100))]);
        Near("Ex. 3.7: γz", 1.04, z.GammaZ);
        // Desaprumo com 3 pilares por pórtico, H = 15,50 m.
        var theta = 1 / (100 * Math.Sqrt(15.5));
        Near("Desaprumo: 1/θa", 482, 1 / (theta * Math.Sqrt((1 + 1 / 3.0) / 2)));
    }

    /// <summary>Ex. 4.4 a 4.8 (p. 286 a 291): flexão composta normal, 20 × 30, d' = 3 cm, C30.</summary>
    [Fact]
    public void Flexao_composta_normal()
    {
        RectangularColumnSection S(double a, double cover = 0.03) => Layers(0.20, 0.30, 2, 2, cover, a, 30);
        // Do ábaco (ω lido com dois algarismos).
        Near("Ex. 4.4: As", 18, Needed(a => S(a), 0, 1.4 * 70.29), 0.05);
        // O livro arma só embaixo com x/d = 0,51; desde 2014 x/d ≤ 0,45 (14.6.4.3) e entra armadura de compressão.
        var beam = RectangularBeamFlexure.Design(0.20, 0.30, 0.27, 0.03, 1.4 * 70.29, C30);
        Near("Ex. 4.5: As + As'", 11.11, 1e4 * (beam.As + beam.AsCompression), 0.1);
        Assert.True(beam.DoubleReinforced);
        Near("Ex. 4.6: As com N 367", 11.8, Needed(a => S(a), 1.4 * 367, 1.4 * 70.29), 0.05);
        foreach (var (n, k, book) in new[] { (-276.0, 0.0, 8.9), (0, 110, 29.6), (367, 110, 21.9), (643, 55, 11.8), (1010, 55, 23.7), (937, 0, 5.9) })
            Near($"Ex. 4.7, N {n}, M {k}: As", book, Needed(a => S(a), 1.4 * n, 1.4 * k), 0.05, 0.9);
        Near("Ex. 4.8, seção A, M 28: As", 12.4, Needed(a => S(a), 1.4 * 918, 1.4 * 28), 0.06);
        Near("Ex. 4.8, seção A, M 56: As", 20.7, Needed(a => S(a), 1.4 * 918, 1.4 * 56), 0.05);
        Near("Ex. 4.8, seção B, M 56: As", 26.6, Needed(a => S(a, 0.075), 1.4 * 918, 1.4 * 56), 0.05);
    }

    /// <summary>Ex. 4.11 (p. 294 a 296): flexão oblíqua, 30 × 60, Nd = 1550 kN, ex = 7,5 e ey = 20 cm, C20, d' = 3 cm.</summary>
    [Fact]
    public void Flexao_composta_obliqua()
    {
        // Oito barras: uma por canto e uma no meio de cada borda.
        RectangularColumnSection Eight(double a) => new(0.30, 0.60, (from x in new[] { -0.12, 0, 0.12 } from y in new[] { -0.27, 0, 0.27 } where x != 0 || y != 0
            select new ReinforcingBar(x, y, a * 1e-4 / 8)).ToList(), C20, fibers: 200);
        Near("Ex. 4.11, 8 barras: As", 39.6, Needed(Eight, 1550, 1550 * 0.20, 1550 * 0.075), 0.08);
        Near("Ex. 4.11, 5 barras por lado: As", 48.5, Needed(a => Layers(0.30, 0.60, 5, 2, 0.03, a), 1550, 1550 * 0.20, 1550 * 0.075), 0.12);
    }

    /// <summary>Ex. 5.8 e 5.9 (p. 387 a 392): pilar 12 × 30 com momentos nas pontas, ℓe = 3 m, C20 e γn = 1,35.</summary>
    [Fact]
    public void Pilar_de_extremidade()
    {
        foreach (var (n, lambda1, e2, total) in new[] { (100.0, 86.0, 3.75, 7.39), (200, 74.0, 3.03, 4.85) })
        {
            var nd = 1.35 * 1.4 * n;
            var r = ColumnSecondOrder.Design(0.30, 0.12, 3, nd, 1.35 * 1.4 * 9.1, -1.35 * 1.4 * 4.3, C20, minimumFloor: false);
            Near($"Pilar 12 × 30, N {n}: λ", 86.5, r.Lambda);
            // O livro arredonda αb de 0,411 para 0,4.
            Near($"Pilar 12 × 30, N {n}: λ1", lambda1, r.Lambda1, 0.03);
            Near($"Pilar 12 × 30, N {n}: e2", e2, 100 * ((r.AlphaB * r.M1dA + nd * 0.9 * Math.Min(0.005 / (0.12 * (nd / (0.036 * C20.Fcd) + 0.5)), 0.005 / 0.12)) - r.AlphaB * r.M1dA) / nd);
            Near($"Pilar 12 × 30, N {n}: e total", Math.Max(total, 910 / n), 100 * r.MdTotal / nd);
        }
    }

    /// <summary>Ex. 5.10 a 5.13 (p. 393 a 427): pilares 20 × 40 e 20 × 75 de edifício, C20, d' = 4 cm.</summary>
    [Fact]
    public void Pilares_de_edificio()
    {
        const double nd = 1.4 * 816;
        // O livro soma o desaprumo ao momento da viga na extremidade: 1,48 + 1,75 = 3,23 cm.
        Near("Ex. 5.10: As", 18.4, Needed(a => Layers(0.40, 0.20, 2, 3, 0.04, a), nd, nd * 0.0323), 0.06);
        var r = ColumnSecondOrder.Design(0.20, 0.40, 3.5, nd, 0, 0, C20);
        Near("Ex. 5.10, y: e1,min", 2.7, 100 * r.M1dMin / nd);
        Assert.False(r.SecondOrderConsidered);
        var x = ColumnSecondOrder.Design(0.40, 0.20, 3.4, nd, 0, 0, C20);
        Near("Ex. 5.11, y: e2", 1.93, 100 * (x.MdTotal - x.M1dMin) / nd);
        Near("Ex. 5.11: As", 16.3, Needed(a => Layers(0.20, 0.40, 4, 2, 0.04, a), nd, nd * 0.0068, nd * 0.02805), 0.12);
        Near("Ex. 5.12: As", 17.1, Needed(a => Layers(0.20, 0.40, 4, 2, 0.04, a), nd, nd * 0.0157, nd * 0.0323), 0.25);
        foreach (var (h, n, e2, book) in new[] { (0.75, 1500.0, 1.52, 32.0), (0.375, 750, 1.52, 17.0) })
        {
            var p = ColumnSecondOrder.Design(h, 0.20, 3, 1.4 * n, 0, 0, C20);
            Near($"Ex. 5.13, 20 × {100 * h}: e2", e2, 100 * (p.MdTotal - p.M1dMin) / (1.4 * n));
            Near($"Ex. 5.13, 20 × {100 * h}: As", book, Needed(a => Layers(h, 0.20, 2, 5, 0.04, a), 1.4 * n, p.MdTotal), 0.1);
        }

        var light = ColumnSecondOrder.Design(0.75, 0.20, 3, 1050, 0, 0, C20);
        Near("Ex. 5.13, 6º andar: e2", 2.25, 100 * (light.MdTotal - light.M1dMin) / 1050);
        Assert.True(Layers(0.75, 0.20, 2, 5, 0.04, 6).Utilization(1050, light.MdTotal, 0) < 1);
    }

    /// <summary>Ex. 6.1 (p. 461 a 466): 2 × 2 m, pilar 30 × 30, h = 59, Nk = 800 kN, σadm = 200 kPa, C20.</summary>
    [Fact]
    public void Sapata_centrada()
    {
        var r = FoundationDesigner.Footing(1, new FootingData(2, 2, 0.59, 0.30, 0.30, 0.045, 20, 220) { Weight = 0 }, Loads(800));
        Near("Ex. 6.1: σ no solo", 200, Value(r, "SOLO", "σmáx"));
        // O livro não desconta a reação do solo sob o pilar (2,25 %).
        Near("Ex. 6.1: τSd", 1744, Value(r, "BIELA_PILAR", "τSd"), 0.03);
        Near("Ex. 6.1: τRd2", 3548, Value(r, "BIELA_PILAR", "τRd2"));
        // Tirante das bielas (partem de ap/4) com d; o livro, viga em balanço a partir da face, com kz.
        Near("Ex. 6.1: As das bielas", 9.49, 1e4 * StrutAndTie.TieSteel(SpreadFooting.Tie(1120, 2, 0.30, 0.535)!.Value), 0.09);
    }

    /// <summary>Ex. 6.4 e 6.5 (p. 488 a 501): 2,5 × 2,5 m, pilar 30 × 30, h = 73,5, d = 68, Nk = 600 kN, com 100 e 270 kN·m.</summary>
    // O livro põe no tirante o momento da pressão trapezoidal; o Reação, a pressão máxima em toda a base (a favor da segurança).
    [Fact]
    public void Sapata_excentrica()
    {
        foreach (var (id, m, max, steel) in new[] { ("6.4", 100.0, 134.4, 9.62), ("6.5", 270, 200, 13.28) })
        {
            var r = FoundationDesigner.Footing(1, new FootingData(2.5, 2.5, 0.735, 0.30, 0.30, 0.045, 20, 200) { Weight = 0 }, Loads(600, m));
            Near($"Ex. {id}: σmáx", max, Value(r, "SOLO", "σmáx"));
            Near($"Ex. {id}: As na direção do momento", steel, 1e4 * StrutAndTie.TieSteel(SpreadFooting.Tie(Value(r, "BIELA_PILAR", "Nd,eq"), 2.5, 0.30, 0.68)!.Value), 0.25);
        }
    }

    /// <summary>Ex. 6.6 (p. 503 a 518): sapata de divisa 1,60 × 1,80 com viga alavanca, N1 = 1190 kN, vão 3,95 m.</summary>
    [Fact]
    public void Sapata_de_divisa()
    {
        var e = AssociatedFootings.Edge(1190, 3.95, 1.60, 0.50, 0, 500);
        Near("Ex. 6.6: R1", 1382.5, e.EdgeReaction);
        Near("Ex. 6.6: alívio", 192.5, e.Relief);
        var (edge, span, moment, _) = AssociatedFootings.LeverForces(1190, 0, 3.95, 1.60, 0.50, 0);
        Near("Ex. 6.6: V na face do pilar", 758, edge);
        Near("Ex. 6.6: V no vão", 192.5, span);
        Near("Ex. 6.6: M máximo", 522, moment);
        Near("Ex. 6.6: As da viga (M 500,5)", 18.10, 1e4 * RectangularBeamFlexure.Design(0.30, 1.10, 1.0, 0.04, 1.4 * 500.5, C20).As, 0.03);
        // O livro esquece o 0,9 do braço de alavanca (17.4.2.2): faltam 10 % de estribo.
        Near("Ex. 6.6: Asw/s com z = d", 19.8, 1e4 * 0.9 * BeamShear.ModelI(0.30, 1.0, 1.4 * 758, C20).AswPerS);
    }

    /// <summary>Ex. 7.2, 7.4 e 7.5 (p. 549 a 572): blocos sobre duas e três estacas. O livro toma z = 0,9·d, o Reação, d.</summary>
    [Fact]
    public void Blocos()
    {
        double Pile(double diameter) => Math.PI * diameter * diameter / 4;
        var two = PileCap.Design(2, 0.30, 0.05, 1.4 * 400, 0.364, 0.04, Pile(0.20), C25);
        Near("Ex. 7.2: tensão no pilar", 22.15, two.StressAtColumn / 1000, 0.08);
        Near("Ex. 7.2: tensão na estaca", 14.1, two.StressAtPile / 1000, 0.08);
        Near("Ex. 7.2: As com z = 0,9·d", 4.91, two.TieSteel * 1e4 / 0.9);
        var three = PileCap.Design(3, 0.90 / Math.Sqrt(3), 0.084, 1.4 * 800, 0.484, 0.27 * 0.27, Pile(0.30), C30);
        Near("Ex. 7.4: tensão no pilar", 30.7, three.StressAtColumn / 1000, 0.1);
        Near("Ex. 7.4: tensão na estaca", 10.56, three.StressAtPile / 1000, 0.1);
        Near("Ex. 7.4: As por lado com z = 0,9·d", 5.0, three.TieSteel * 1e4 / 0.9, 0.25);
        var r = PileCap.Reactions([(-0.30, 0), (0.30, 0)], 300, 0, 30);
        Near("Ex. 7.5: reação maior", 200, r.Max());
        Near("Ex. 7.5: reação menor", 100, r.Min());
    }

    /// <summary>
    /// Pilar circular sobre a fundação: a tensão junto ao pilar é a do contorno π·D na sapata (19.5.3.1) e a da área π·D²/4 no bloco
    /// (22.7). O quadrado de lado D, com que o pilar fica gravado, tem 27 % a mais dos dois.
    /// </summary>
    [Fact]
    public void Pilar_circular_na_fundacao()
    {
        const double diameter = 0.40;
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial();
        var m = new StructuralModel();
        var (foot, head) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3));
        m.AddSupport(Support.Fixed(foot));
        m.AddMember(new Member(1, foot, head, new CircleSection(diameter).ToCoreSection(), concrete) { Design = new MemberDesign { Role = MemberRole.Column } });
        var footing = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, diameter, diameter)], 2, 2, 0.65, 0.045, 25_000) { SoilPressure = 300 };
        var cap = new Foundation(2, FoundationKind.PileCap, [new FoundationColumn(1, diameter, diameter)], 1.5, 0.6, 0.65, 0.05, 25_000)
            { Piles = [new(-0.45, 0), new(0.45, 0)], PileDiameter = 0.30, PileCapacity = 600 };
        var d = 0.65 - 0.055;
        var r = FoundationChecks.Check(m, footing, _ => Loads(900));
        Near("Sapata sob Ø40: τSd", 1260 * (1 - Math.PI * 0.04 / 4) / (Math.PI * diameter * d), Value(r, "BIELA_PILAR", "τSd"), 0.01);
        r = FoundationChecks.Check(m, cap, _ => Loads(900));
        var tan = Value(r, "BIELA_PILAR", "tg θ");
        Near("Bloco sob Ø40: tensão no pilar", 1260 / (Math.PI * 0.16 / 4) * (1 + 1 / (tan * tan)), Value(r, "BIELA_PILAR", "σ"), 0.01);
    }
}
