using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Galpão de 20 × 30 m com tesouras treliçadas: A. C. F. B. Pinheiro, <i>Estruturas metálicas: cálculos, detalhes, exercícios e
/// projetos</i>, 2. ed., Blucher, 2005, cap. 11 (p. 155 a 213), pela NBR 8800:1986. O vento até o pórtico está em WindTextbookTests.
/// </summary>
public sealed class GalpaoPinheiroTests
{
    private static readonly Material Steel = SteelGrades.MR250.ToCoreMaterial();

    private static CatalogProfile P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d);

    private static Section Pair(string d, CompositeArrangement a, double gap = 9.52, double spacing = 0) => CompositeReferences.ToSection(new CompositeSection(P(d), a,
        CompositeConnection.BattenPlates, new CompositeData { Separation = gap, BattenSpacing = spacing, BattenWidth = 60, BattenHeight = 60, BattenThickness = 9.5 }));

    private const string L76 = "L 76,20 x 6,35", L63 = "L 63,50 x 6,35", L50 = "L 50,80 x 6,35", L31 = "L 31,75 x 6,35", L127 = "L 127,00 x 9,53";

    // Tesoura da fig. 11.32: A a B em y = 0 e 20 m, nós como no livro. Barras articuladas.
    private static readonly string Bottom = "ALMNOPQRB", Top = "CDEFGHIJK";
    private static readonly string[] Bars = ["CD", "DE", "EF", "FG", "GH", "HI", "IJ", "JK", "AL", "LM", "MN", "NO", "OP", "PQ", "QR", "BR", "AC", "DL", "EM", "FN", "GO", "HP", "IQ", "JR", "BK", "AD", "DM", "EN", "GN", "GP", "IP", "JQ", "BJ"];

    private static Section Of(string bar) => bar switch
    {
        "AC" or "BK" => P(L31).ToCoreSection(),
        "DL" or "JR" => P(L50).ToCoreSection(),
        "EM" or "IQ" => Pair(L31, CompositeArrangement.DoubleVertex, spacing: 560),
        "FN" or "HP" or "GO" => Pair(L50, CompositeArrangement.DoubleVertex, spacing: 727),
        "EN" or "IP" => Pair(L50, CompositeArrangement.DoubleVertex, spacing: 839),
        "GN" or "GP" => Pair(L63, CompositeArrangement.DoubleVertex, spacing: 1000),
        _ => Pair(L76, CompositeArrangement.DoubleTee, spacing: 640),
    };

    private static StructuralModel Truss()
    {
        var m = new StructuralModel();
        for (var i = 0; i < 9; i++)
        {
            m.AddNode(Bottom[i], 2.5 * i, 0, 0);
            m.AddNode(Top[i], 2.5 * i, 0, 0.9 + (10 - Math.Abs(10 - 2.5 * i)) * Math.Tan(Math.PI / 12));
        }

        foreach (var (b, i) in Bars.Select((b, i) => (b, i + 1)))
            m.AddMember(new Member(i, m.GetNode(b[0]), m.GetNode(b[1]), Of(b), Steel, MemberBehavior.Truss));
        m.AddSupport(Support.Pinned(m.GetNode('A')));
        m.AddSupport(new Support(m.GetNode('B'), [false, true, true, false, false, false]));
        foreach (var n in m.Nodes.Where(n => n.Id is not ('A' or 'B')))
            m.AddSupport(new Support(n, [false, true, false, false, false, false]));
        LoadCase Case(string name, LoadNature nature, double vertical, double left = 0, double right = 0, double wallLeft = 0, double wallRight = 0)
        {
            var c = new LoadCase(name) { Nature = nature };
            var (sin, cos) = Math.SinCos(Math.PI / 12);
            for (var i = 0; i < 9; i++)
            {
                var half = i is 0 or 8 ? 0.5 : 1;
                var (l, r) = (i < 4 ? left * half : i == 4 ? left / 2 : 0, i > 4 ? right * half : i == 4 ? right / 2 : 0);
                c.Add(new NodalLoad(m.GetNode(Top[i]), Fx: (r - l) * sin, Fz: (r + l) * cos - vertical * half));
            }

            foreach (var n in "AC") c.Add(new NodalLoad(m.GetNode(n), Fx: wallLeft));
            foreach (var n in "BK") c.Add(new NodalLoad(m.GetNode(n), Fx: wallRight));
            m.AddLoadCase(c);
            return c;
        }

        var (g, q) = (Case("PP", LoadNature.Permanent, 5.7), Case("SC", LoadNature.Variable, 3.75));
        var (v1, v2) = (Case("V1", LoadNature.Wind, 0, 7.092, 3.546, 0.41, 0.81), Case("V2", LoadNature.Wind, 0, 4.142, 0.596, 0.815, 0.081));
        m.AddCombination(new LoadCombination("ELU PP+SC", [(g, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU PP+V1", [(g, 1.4), (v1, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU PP+V2", [(g, 1.4), (v2, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [(g, 1), (q, 1)]) { Kind = CombinationKind.ServiceRare });
        return m;
    }

    // Normais do livro (N, tração positiva), p. 171 a 184: peso próprio, sobrecarga (0,66 do peso próprio) e vento, caso 1.
    // O livro arredonda os ângulos: no nó P o equilíbrio dele fecha com 126 N de sobra (p. 184).
    private static readonly Dictionary<string, (double Pp, double Wind)> Book = new()
    {
        ["CD"] = (0, 526), ["DE"] = (-39459.8, 40243), ["EF"] = (-37807.3, 38197), ["FG"] = (-37807.3, 40098), ["GH"] = (-37807.3, 35602),
        ["HI"] = (-37807.3, 34652), ["IJ"] = (-39459.8, 33733), ["JK"] = (0, 1314), ["AL"] = (31995.3, -33545), ["LM"] = (31995.3, -33545),
        ["MN"] = (38275.9, -38172), ["NO"] = (31702, -26849), ["OP"] = (31702, -26849), ["PQ"] = (38275.9, -29587), ["QR"] = (31995.3, -23796),
        ["BR"] = (31995.3, -23796), ["AC"] = (-2850, 3561), ["DL"] = (0, 0), ["EM"] = (-3916.2, 2906), ["FN"] = (-5700, 7342), ["GO"] = (0, 0),
        ["HP"] = (-5700, 3671), ["IQ"] = (-3916.2, 3637), ["JR"] = (0, 0), ["BK"] = (-2850, 2053), ["AD"] = (-37641.5, 37674), ["DM"] = (7389, -5464),
        ["EN"] = (-2166, 5118), ["GN"] = (8721, -13121), ["GP"] = (8721, -4510), ["IP"] = (-2166, 40), ["JQ"] = (7389, -6838), ["BJ"] = (-37641.5, 29056),
    };

    [Fact]
    public void Esforcos_da_tesoura()
    {
        var m = Truss();
        void Check(string name, Func<(double Pp, double Wind), double> book, double ha, double va, double vb)
        {
            var r = LinearStaticAnalysis.Run(m, m.LoadCases.Single(c => c.Name == name));
            for (var i = 0; i < Bars.Length; i++)
            {
                var expected = book(Book[Bars[i]]);
                Assert.True(Math.Abs(1000 * r.InternalForcesAt(i + 1, 0).N - expected) < Math.Max(240, 0.01 * Math.Abs(expected)), $"{name} {Bars[i]}: {1000 * r.InternalForcesAt(i + 1, 0).N:0} contra {expected:0}");
            }

            Assert.Equal(ha, r.Reaction('A').Fx, 0.003);
            Assert.Equal(va, r.Reaction('A').Fz, 0.03);
            Assert.Equal(vb, r.Reaction('B').Fz, 0.03);
        }

        Check("PP", b => b.Pp, 0, 22.8, 22.8);
        // O livro usa 0,66 (15.048 N); 3750/5700 = 0,658.
        Check("SC", b => 0.658 * b.Pp, 0, 15.0, 15.0);
        Check("V1", b => b.Wind, 1.231, -23.597, -17.505);

        // Vento, caso 2 (p. 184): as reações verticais batem. A horizontal do livro, 2.415 N, não fecha com as cargas da
        // fig. 11.61: 4 × 4.142·sen 15° − 4 × 596·sen 15° − 2 × 815 − 2 × 81 = 1.879 N.
        var v2 = LinearStaticAnalysis.Run(m, m.LoadCases.Single(c => c.Name == "V2"));
        Assert.Equal(-12.18, v2.Reaction('A').Fz, 0.03);
        Assert.Equal(-6.123, v2.Reaction('B').Fz, 0.03);
        Assert.Equal(1.879, v2.Reaction('A').Fx, 0.001);
    }

    /// <summary>
    /// Compressão das barras (p. 185 a 192). Esbeltez: a mesma do livro, também nas cantoneiras opostas pelo vértice, em que o
    /// eixo de menor inércia é inclinado. Resistência (kN): o livro usa 0,9·Q·ρ·A·f_y com a curva "c" da NBR 8800:1986; a de
    /// 2024 usa a curva única e γ_a1 = 1,10 (1,05 a 1,21 vez o livro) e, nas duplas com presilhas, desconta a deformação delas
    /// (0,87 a 0,94 vez).
    /// </summary>
    [Fact]
    public void Compressao_das_barras_da_tesoura()
    {
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(Truss()));
        var results = new SteelMemberDesigner().Check(set.Model!, new ResultDesignForces(set)).ToDictionary(r => Bars[r.MemberId - 1]);
        foreach (var (bar, slenderness, book, expected) in new[]
        {
            ("DE", 109.7, 181.4, 220.3), ("AC", 147.0, 23.13, 24.4), ("EM", 190.0, 30.14, 26.4), ("FN", 149.0, 75.54, 71.0),
            ("AD", 125.0, 152.2, 180.6), ("EN", 172.0, 59.45, 53.3), ("GN", 176.0, 73.17, 65.0),
        })
        {
            double Value(string id) => results[bar].Checks.Single(c => c.Id == id).Trail.Value;
            Assert.Equal(slenderness, Value("nbr8800.esbeltez"), 0.03 * slenderness);
            Assert.Equal(expected, Value("nbr8800.compressao"), 0.005 * expected);
            Assert.InRange(expected / book, 0.87, 1.22);
        }

        // Como no livro, a tesoura toda passa.
        Assert.All(results.Values.Where(r => r.Checks.Count > 0), r => Assert.Equal(CheckStatus.Ok, r.Status));
    }

    /// <summary>
    /// Ligações da tesoura (p. 189 a 193): o livro solda montantes e diagonais na cartela com filete de 5 mm. Os 9 montantes e
    /// diagonais de 2L pelos vértices agora ganham cartela soldada como as 2L costas com costas, e toda ponta que não
    /// continua fica ligada; as ligações atendem com os esforços do cálculo.
    /// </summary>
    [Fact]
    public void Ligacoes_da_tesoura()
    {
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(Truss()));
        var (model, forces) = (set.Model!, new ResultDesignForces(set));
        var made = Reacao.Connections.Design.ConnectionGenerator.GeneratePreferred(model, new Reacao.Connections.Design.ConnectionPreference(), forces);
        var linked = made.Connections.SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        var vertex = model.Members.Where(m => m.Section.Profile?.Arrangement == nameof(CompositeArrangement.DoubleVertex)).ToList();
        Assert.Equal(9, vertex.Count);
        Assert.All(vertex.SelectMany(m => new[] { (m.Start.Id, m.Id), (m.End.Id, m.Id) }), e => Assert.Contains(e, linked));
        model.Connections = made.Connections;
        var results = Reacao.Connections.Design.ConnectionChecks.Run(model, forces).Where(r => vertex.Any(m => r.Connection.SupportedMember == m.Id
            || r.Connection.SupportingMember == m.Id || (r.Connection as GenericConnection)?.OtherMembers?.Contains(m.Id) == true)).ToList();
        Assert.NotEmpty(results);
        Assert.All(results, r => Assert.True(r.Problem is null && r.Trail!.Verdict!.Ok, $"ligação {r.Connection.Id}: {r.Problem} {r.Trail?.Verdict?.Utilization:0.00}"));
    }

    private static Reacao.Solver.IResultState Of(ResultSet r, string name) => r.States.First(s => s.Name == name).State!;

    // Terça (fig. 11.20 e 11.21): cargas nas direções dos eixos da seção, com a corrente no meio do vão (apoio no eixo fraco).
    private static StructuralModel Purlin()
    {
        var m = new StructuralModel();
        var (a, c, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 3, 0, 0), m.AddNode(3, 6, 0, 0));
        var design = new MemberDesign { Role = MemberRole.Purlin, LateralBuckling = new LateralBuckling { Top = new FlangeBracing { UnbracedLength = 0.01 }, Bottom = new FlangeBracing { UnbracedLength = 0.01 } } };
        m.AddMember(new Member(1, a, c, P("U 152 x 12,2").ToCoreSection(), Steel) { Design = design });
        m.AddMember(new Member(2, c, b, P("U 152 x 12,2").ToCoreSection(), Steel) { Design = design });
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(c, [false, true, false, false, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        LoadCase Case(string name, LoadNature nature, double qx, double qy)
        {
            var k = new LoadCase(name) { Nature = nature };
            foreach (var member in m.Members) { k.Add(new MemberUniformLoad(member, LoadDirection.GlobalY, qy)); k.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -qx)); }
            m.AddLoadCase(k);
            return k;
        }

        var (g, q, w) = (Case("PP", LoadNature.Permanent, 0.454, 0.1216), Case("SC", LoadNature.Variable, 0.628, 0.1684), Case("V", LoadNature.Wind, -1.6, 0));
        m.AddCombination(new LoadCombination("ELU SC", [(g, 1.4), (q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU V", [(g, 1.4), (w, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [(g, 1), (q, 1)]) { Kind = CombinationKind.ServiceRare });
        return m;
    }

    /// <summary>
    /// Terça U 152 × 12,2 (p. 164 a 167): M_x 4.869 e 5.157 N·m, M_y 327 e 138 N·m, V 3.438 N e flecha de 16,3 mm (com
    /// E = 205 GPa; 200 na edição atual). A interação do livro, 0,60, cai para 0,51: ele toma Z = 1,12·W nos dois eixos, e no
    /// eixo fraco a NBR 8800:2024 aceita até 1,5·W.
    /// </summary>
    [Fact]
    public void Terca()
    {
        var m = Purlin();
        var r = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        foreach (var (name, mx, my) in new[] { ("ELU SC", 4.869, 0.327), ("ELU V", -5.157, 0.138) })
        {
            var f = Of(r, name).InternalForcesAt(1, 3);
            Assert.Equal(1.4 * mx, f.My, 0.005);
            Assert.Equal(1.4 * my, f.Mz, 0.005);
        }

        Assert.Equal(1.4 * 3.438, Math.Abs(Of(r, "ELU V").InternalForcesAt(1, 0).Vz), 0.005);
        // A deformação por cortante (perfil de catálogo, se o cálculo a incluir) fica fora: M/(G·A_s) no meio do vão.
        var shear = 4.869 / (77e6 * 0.1524 * 0.00508);
        Assert.InRange(-Of(r, "ELS").Displacement(2).Uz, 0.01631 * 205 / 200 * 0.995, 0.01631 * 205 / 200 * 1.005 + shear);

        var checks = new SteelMemberDesigner().Check(r.Model!, new ResultDesignForces(r))[0].Checks.ToDictionary(c => c.Id);
        // 0,9 × 20.076 N·m no livro, com Z = 1,12·W; o catálogo traz o Z da seção.
        Assert.Equal(0.9 * 20.076, checks["nbr8800.flexao.x"].Trail.Value, 1.3);
        Assert.Equal(104.49, checks["nbr8800.cortante.alma"].Trail.Value, 1.5);
        Assert.InRange(checks["nbr8800.interacao"].Utilization, 0.48, 0.60);
        Assert.True(checks["nbr8800.flexao.y"].Trail.Value >= 0.9 * 2.284);
    }

    // Coluna (fig. 11.70 a 11.73): 2 U com as abas para dentro e 50 mm entre as pontas, engastada na base.
    private static StructuralModel Column()
    {
        var m = new StructuralModel();
        var (a, c, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 2.5), m.AddNode(3, 0, 0, 5));
        var s = CompositeReferences.ToSection(new CompositeSection(P("U 203 x 17,1"), CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 50, BattenSpacing = 310, BattenHeight = 100, BattenWidth = 150, BattenThickness = 8 }));
        var d = new MemberDesign { Role = MemberRole.Column, BucklingY = BucklingAxis.WithLength(3.5), BucklingZ = BucklingAxis.WithLength(3.5) };
        m.AddMember(new Member(1, a, c, s, Steel) { Design = d });
        m.AddMember(new Member(2, c, b, s, Steel) { Design = d });
        m.AddSupport(Support.Fixed(a));
        LoadCase Case(string name, double n, double h, double mid)
        {
            var k = new LoadCase(name) { Nature = LoadNature.Wind };
            k.Add(new NodalLoad(b, Fx: h, Fz: -n));
            if (mid > 0) k.Add(new NodalLoad(c, Fx: 2 * mid, Fz: -0.825));
            m.AddLoadCase(k);
            return k;
        }

        m.AddCombination(new LoadCombination("ELU 1", [(Case("C1", 40, 0, 0), 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELU 2", [(Case("C2", 35, 5.1, 1.32), 1.4)]) { Kind = CombinationKind.UltimateNormal });
        return m;
    }

    /// <summary>
    /// Coluna de 2 U 203 × 17,1 (p. 195 a 198), K = 0,7 e λ_x 44,5 do livro. Momento na base 32,1 kN·m e cortante de 10,4 kN.
    /// O livro dá interação 0,40 porque conta duas vezes as duas peças no momento resistente (127,3 kN·m = 2 × 0,9 × 70,7, e o
    /// momento de plastificação de 74,3 kN·m já é o das duas); sem isso, 0,06 + 44,9/63,6 = 0,73. O Reação dá 0,88: cada U leva
    /// metade do momento com a FLT dele, sem o trabalho conjunto das presilhas (a favor da segurança, docs/limitacoes.md).
    /// O livro também troca I_y do U (54,1) por I_x (1.344,3) na inércia da dupla em torno do eixo livre (4.674 cm⁴): são 2.099.
    /// </summary>
    [Fact]
    public void Coluna()
    {
        var m = Column();
        Assert.Equal(2094e-8, m.Members.First().Section.InertiaZ, 0.01 * 2094e-8);
        Assert.Equal(2688.6e-8, m.Members.First().Section.InertiaY, 0.02 * 2688.6e-8);
        var r = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        var f = Of(r, "ELU 2").InternalForcesAt(1, 0);
        Assert.Equal(44.94, Math.Abs(f.My), 0.01);
        var checks = new SteelMemberDesigner().Check(r.Model!, new ResultDesignForces(r))[0].Checks.ToDictionary(c => c.Id);
        Assert.Equal(306.6, checks["nbr8800.cortante.alma"].Trail.Value, 0.02 * 306.6);
        Assert.InRange(checks["nbr8800.flexao.x"].Trail.Value, 0.8 * 63.6, 63.6);
        Assert.InRange(checks["nbr8800.interacao"].Utilization, 0.73, 0.90);
    }

    /// <summary>
    /// Base (p. 199 a 202): placa de 400 × 400 mm, 4 chumbadores de 25 mm a 300 mm, f_ck 20 MPa, N 51,3 kN, M 44,9 kN·m. O livro
    /// tira 89 kN por chumbador de R = 1,5·M/L, sem descontar a compressão; pelo equilíbrio de 6.7 são 52,5 kN. A placa de 15 mm
    /// do livro depende das nervuras de 200 mm; lisa, precisa de 44 mm. Ligações: parafuso A307 de 5/8" em corte duplo
    /// (36,8 kN no livro, 54,9 na edição atual), rosca de barra A36 (95,6 → 109,1 kN; γ_a2 = 1,35) e filete de 5 mm
    /// (660 → 652 N/mm, p. 192).
    /// </summary>
    [Fact]
    public void Base_e_ligacoes()
    {
        var steel = ConnectionMaterials.Steel("ASTM A36");
        var b = new ColumnBase(0.2032, 0.164, 0.0056, 1, 4, 0.025, 0.05, 0.3, 0.1516, 0.015, ConnectionMaterials.Steel("MR250"), steel, 20e3);
        Assert.Equal(0.40, b.Lx, 0.005);
        var r = Nbr8800ColumnBase.Check(b, 51.31, 44.94, 14.53);
        // Equilíbrio à mão: bloco de tensões σ = 12.143 kN/m² na largura de 400 mm, momento em torno dos chumbadores tracionados.
        var (width, stress, arm, half) = (0.4, 12142.86, 0.1516, 0.2016);
        var (lever, moment) = (arm + half, 44.94 + 51.31 * 0.1516);
        var y = lever - Math.Sqrt(lever * lever - 2 * moment / (stress * width));
        Assert.Equal((stress * width * y - 51.31) / 2, r.AnchorTension, 0.3);
        Assert.InRange(r.AnchorTension, 50, 89);
        Assert.InRange(r.MinPlateThickness, 0.040, 0.047);

        Assert.Equal(95.55 / 0.65 / 1.35, Nbr8800Connections.BoltTension(0.025, BoltMaterial.Rod(steel)).Resistance, 0.5);
        Assert.Equal(54.9, Nbr8800Connections.BoltShear(0.0159, BoltMaterial.A307, true, 2).Resistance, 0.1);
        Assert.Equal(66.0, Nbr8800Connections.FilletWeld(0.005, 0.1, 415e3).Resistance, 1.0);
    }

    /// <summary>Contraventamento da cobertura (p. 206 a 208): 2.000 N por nó, 8 painéis de 2,5 × 6 m, X só à tração.</summary>
    [Fact]
    public void Contraventamento_da_cobertura()
    {
        var m = new StructuralModel();
        var s = Pair(L127, CompositeArrangement.DoubleTee);
        var (a, b) = (Enumerable.Range(0, 9).Select(i => m.AddNode(i + 1, 2.5 * i, 0, 0)).ToArray(), Enumerable.Range(0, 9).Select(i => m.AddNode(i + 11, 2.5 * i, 0, 6)).ToArray());
        var id = 1;
        Member Bar(Node i, Node j, bool tie = false)
        {
            var x = new Member(id++, i, j, s, Steel, MemberBehavior.Truss) { AxialLimit = tie ? AxialLimit.TensionOnly : AxialLimit.None };
            m.AddMember(x);
            return x;
        }

        var ties = new List<(Member, Member)>();
        for (var i = 0; i < 9; i++) Bar(a[i], b[i]);
        for (var i = 0; i < 8; i++)
        {
            Bar(a[i], a[i + 1]);
            Bar(b[i], b[i + 1]);
            ties.Add((Bar(a[i], b[i + 1], true), Bar(b[i], a[i + 1], true)));
        }

        m.AddSupport(Support.Pinned(a[0]));
        m.AddSupport(new Support(a[8], [false, true, true, false, false, false]));
        foreach (var n in m.Nodes.Where(n => n != a[0] && n != a[8])) m.AddSupport(new Support(n, [false, true, false, false, false, false]));
        var c = new LoadCase("V") { Nature = LoadNature.Wind };
        for (var i = 0; i < 9; i++) c.Add(new NodalLoad(b[i], Fz: i is 0 or 8 ? -1 : -2));
        m.AddLoadCase(c);
        var r = Of(LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m)), "V");
        Assert.Equal(8.0, r.Reaction(a[0].Id).Fz, 1e-3);
        double[] book = [7.583, 5.417, 3.25, 1.083];
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = ties[i];
            var (n1, n2) = (r.InternalForcesAt(x.Id, 0).N, r.InternalForcesAt(y.Id, 0).N);
            Assert.Equal(book[i], Math.Max(n1, n2), 0.002);
            Assert.Equal(0, Math.Min(n1, n2), 0.001);
        }
    }
}
