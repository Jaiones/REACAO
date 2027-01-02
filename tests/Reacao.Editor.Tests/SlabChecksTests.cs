using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Lajes na tela da NBR 6118 (Interface B). As contas são do Reacao.Codes; aqui se confere que os esforços do cálculo
// chegam certos: a laje apoiada em dois lados opostos trabalha como viga de 1 m, M = q·L²/8 no meio do vão (Martha,
// Análise de Estruturas, 2. ed., 2017, cap. 3; Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959,
// cap. 1, flexão cilíndrica), e a punção recebe o normal do pilar que sustenta a laje.
public sealed class SlabChecksTests
{
    private const double E = 26_838_405, Q = 10, H = 0.16;

    private static readonly Material C30 = new("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    private static (StructuralModel Model, LoadCase Case) Slab(double lx, double ly)
    {
        var m = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(lx, 0, 0), new Vector3(lx, ly, 0), new Vector3(0, ly, 0) };
        m.SetPlate(new Plate(1, outline, H, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return (m, q);
    }

    internal static ResultSet Run(StructuralModel m) => AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

    [Fact]
    public void One_way_slab_gets_q_l2_over_8_and_the_steel_of_a_1_m_strip()
    {
        const double L = 4, B = 2;
        var (m, _) = Slab(L, B);
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            }
        }

        // O cálculo recusa modelo sem barras: um pendural fino, articulado, sob o nó 1 (rigidez desprezível na laje).
        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var set = Run(m);
        var row = Assert.Single(SlabChecks.Flexure(m, set));
        Assert.True(row.Ok, row.Error);
        // Centro do elemento mais perto do meio do vão: x = 1,75 m, M = q·x·(L − x)/2 = 19,7 kN·m/m (qL²/8 = 20).
        Assert.InRange(row.MdBottomX, 19.0, 21.0);
        Assert.True(Math.Abs(row.MdTopX) < 0.05 * row.MdBottomX);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        Assert.Equal(H - cover - 0.005, row.D, 6);
        var concrete = new ConcreteDesignParameters(30);
        Assert.Equal(Math.Max(WoodArmer.SteelPerMeter(row.MdBottomX, H, row.D, concrete), row.AsMinBottom), row.AsBottomX, 9);
        Assert.Equal(SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, H, row.D, concrete), row.AsMinBottom, 9);

        // Malha gravada (formato 34): φ5 c/20 em x por baixo fica abaixo da As e não atende (antes saía "atende" igual).
        Assert.True(row.MeshOk);
        m.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.005, 0.20) }];
        var saved = Assert.Single(SlabChecks.Flexure(m, set));
        Assert.Equal(row.AsBottomX / (Math.PI * 0.005 * 0.005 / 4 / 0.20), saved.MeshUtilization, 9);
        Assert.False(saved.MeshOk);
        m.SlabReinforcements = [];

        // Para os negativos: um ponto por casca dentro da laje, com sinal; biapoiada, sem momento negativo.
        var moments = SlabChecks.Moments(m, set);
        Assert.Equal(set.Model!.Shells.Count, moments.Count);
        Assert.All(moments, x => Assert.True(x.Point.X is > 0 and < L && x.Point.Y is > 0 and < B && x.Mx > -1.0));
        Assert.InRange(moments.Max(x => x.Mx), 17.0, 20.0);
    }

    // Painel de 4 × 4 m sobre vigas de 14 × 60, 5 kN/m² e uma parede de 20 kN/m a 0,30 m da viga, dentro da primeira casca da malha de 0,50 m: a
    // cortante da casca é a média dos dois lados da parede, e do lado da viga soma-se P·(1 − t), pelo equilíbrio dela. Tem de dar ao menos a da malha
    // de 0,125 m, com uma fileira inteira entre a parede e a viga. Antes, a maciça dava 0,23 contra 0,31, e a ancoragem da nervura não via a parede.
    [Fact]
    public void Wall_inside_the_first_shell_gives_the_shear_of_the_fine_mesh()
    {
        (StructuralModel Model, ResultSet Set) Solve(double mesh, double wall, bool ribbed)
        {
            var m = new StructuralModel();
            Vector3[] outline = [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)];
            m.SetPlate(new Plate(1, outline, ribbed ? 0.25 : 0.12, C30, mesh)
            {
                LocalAxisX = new Vector3(1, 0, 0),
                System = ribbed ? new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.25, Topping = 0.05 } : null,
            });
            var nodes = new List<Node>();
            foreach (var p in outline)
            {
                nodes.Add(m.AddNode(nodes.Count + 1, p.X, p.Y, 0));
                m.AddSupport(new Support(nodes[^1], [true, true, true, false, false, false]));
            }

            for (var k = 0; k < 4; k++)
                m.AddMember(new Member(k + 1, nodes[k], nodes[(k + 1) % 4], Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.14, 0.60)), C30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            var q = new LoadCase("Q");
            q.Add(new PlatePressure(1, -5));
            q.Add(new PlateLineLoad(1, new Vector3(0.3, 0, 0), new Vector3(0.3, 4, 0), -wall));
            m.AddLoadCase(q);
            m.AddCombination("ELU", (q, 1.0));
            return (m, Run(m));
        }

        double Solid(double mesh) => Solve(mesh, 20, false) is var (m, set) ? Assert.Single(SlabChecks.Flexure(m, set)).ShearUtilization : 0;
        RibbedSlabRow Ribbed(double mesh, double wall) => Solve(mesh, wall, true) is var (m, set) ? Assert.Single(SlabChecks.Ribbed(m, set)) : null!;

        Assert.InRange(Solid(0.5) / Solid(0.125), 1, 1.25);
        var (coarse, fine) = (Ribbed(0.5, 20).Ways!.Value.X.EdgeVd, Ribbed(0.125, 20).Ways!.Value.X.EdgeVd);
        Assert.True(fine > 7); // a uniforme sozinha dá uns 2,8 kN
        Assert.InRange(coarse / fine, 0.95, 1.25);
        Assert.DoesNotContain(Ribbed(0.5, 0.001).Pending, x => x.Code == "NERVURA_ANCORAGEM");
        Assert.Contains(Ribbed(0.5, 80).Pending, x => x.Code == "NERVURA_ANCORAGEM" && x.Message.Contains("cm² ancorados", StringComparison.Ordinal));
    }

    // Faixa biapoiada de 4 m com 10 kN/m² e uma linha de 80 kN/m a 0,50 m do apoio: V na borda = 80·3,5/4 + 10·(2 − 0,25) = 87,5 kN/m a 0,25 m do eixo
    // (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3). A barra de baixo ancora 1,5·V (18.3.2.4-b) no lado da força, e não só a parte da carga uniforme.
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.25)]
    public void Force_near_the_edge_lengthens_the_anchorage_of_the_bottom_bars(double mesh)
    {
        const double L = 4, B = 2;
        var (m, q) = Slab(L, B);
        m.SetPlate(m.Plates.Single() with { MeshSize = mesh });
        var id = 1;
        foreach (var x in new[] { 0.0, L })
        {
            var nodes = Enumerable.Range(0, 5).Select(k => m.AddNode(id++, x, k * 0.5, 0)).ToList();
            foreach (var n in nodes)
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            for (var k = 0; k < 4; k++)
                m.AddMember(new Member(id++, nodes[k], nodes[k + 1], Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.14, 0.40)), C30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        }

        foreach (var k in Enumerable.Range(0, 5))
            q.Add(new NodalLoad(m.AddNode(id++, 0.5, k * 0.5, 0), Fz: k is 0 or 4 ? -20 : -40));
        var set = Run(m);
        var moments = SlabChecks.Moments(m, set);
        Assert.InRange(moments.Where(x => x.Point.X < mesh).Average(x => x.Vx), 0.95 * 87.5, 1.35 * 87.5);

        // A cortante sem estribos (19.4.1) lê o mesmo degrau; VRd1 com o aço de M = 70·0,25 + 10·0,25·3,75/2 = 22,2 kN·m/m no centro da casca de 0,50 m.
        var row = Assert.Single(SlabChecks.Flexure(m, set));
        var concrete = new ConcreteDesignParameters(30);
        Assert.InRange(row.ShearUtilization * SlabShear.VRd1(1, row.D, Math.Max(row.AsMinBottom, WoodArmer.SteelPerMeter(22.2, H, row.D, concrete)), concrete), 0.95 * 87.5, 1.5 * 87.5);

        // Com 3 cm²/m (a resistência não entra aqui), 1,5·V = 131 kN/m usa quase toda a barra, que passa a dobrar em gancho; a carga uniforme pedia 1/3.
        IReadOnlyList<RebarPlacement> Bars(IReadOnlyList<SlabMoment> with) =>
            [.. ConcreteMemberDesigner.SlabRebars(m, 1, (3e-4, 3e-4, 0, 0), with)!.Bars.Where(b => b.Mark.StartsWith("N1", StringComparison.Ordinal))];
        var (bar, plain) = (Bars(moments)[0], Bars([.. moments.Select(x => x with { Vx = 0, Vy = 0 })])[0]);
        Assert.Equal((2, 3), (plain.Points.Count, bar.Points.Count));
        Assert.True(bar.Points.MaxBy(p => p.Z).X < 0); // a dobra sai só do lado da força
    }

    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(10.0, 0.5)]
    [InlineData(1.0, 1.0)]
    public void One_way_slab_shear_is_checked_without_stirrups(double factor, double mesh)
    {
        // NBR 6118:2023, 19.4.1: laje biapoiada de 4 m, V = q·(L/2 − x) a x = d da face do apoio (centro da casca a 0,25 m na
        // malha de 0,5 m; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3), contra VRd1 com a armadura mínima, que
        // governa junto ao apoio sem momento. A cortante própria do elemento dava até 2,6 vezes isso nesta laje; a do
        // equilíbrio dos momentos fica a 5 %. Com 10 kN/m² passa folgado; com 100 kN/m² a laje de 16 cm pede estribos.
        const double L = 4, B = 2;
        var (m, q) = Slab(L, B);
        m.SetPlate(m.Plates.Single() with { MeshSize = mesh });
        m.RemoveCombinations(_ => true);
        m.AddCombination("ELU", (q, factor));
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            }
        }

        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var row = Assert.Single(SlabChecks.Flexure(m, Run(m)));
        Assert.True(row.Ok, row.Error);
        var expected = factor * Q * (L / 2 - row.D) / SlabShear.VRd1(1, row.D, row.AsMinBottom, new ConcreteDesignParameters(30));
        // Com 100 kN/m² a casca junto ao apoio já pede mais que a mínima, e VRd1 sobe.
        Assert.InRange(row.ShearUtilization, (factor > 1 ? 0.88 : 0.95) * expected, 1.05 * expected);
        Assert.Equal("ELU", row.ShearCombination);
        Assert.Equal(expected <= 1, row.MeshOk);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Precast_plank_spans_with_the_whole_depth_and_crosses_the_joints_with_the_topping(bool along)
    {
        // Pré-laje de 5 cm com capa de 11 cm, a mesma faixa biapoiada de 4 m. Contato (NBR 9062:2017, 6.3.3 e Tabela 10 sem costura): do apoio ao
        // meio do vão, Fd = Md/(0,9·d) em av = L/2, ou τSd = q·L/4/(0,9·d), contra 0,3·fctd. A conta é na direção das placas: atravessada, a faixa
        // só tem a cortante desprezível da outra direção, e a flexão do vão fica só com a capa.
        const double L = 4, B = 2;
        var (m, _) = Slab(L, B);
        m.SetPlate(m.Plates.Single() with
        {
            System = new SlabSystem(SlabType.PrecastPlank) { Direction = along ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0), RibSpacing = 0.5, Topping = 0.11, Product = "TR 08645" },
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var set = Run(m);
        var row = Assert.Single(SlabChecks.Flexure(m, set));
        Assert.True(row.Ok, row.Error);
        Assert.InRange(row.MdBottomX, 19.0, 21.0); // a análise é a da maciça
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var concrete = new ConcreteDesignParameters(30);
        var (h, d) = along ? (H, H - cover - 0.005) : (0.11, 0.11 - cover - 0.005);
        Assert.Equal(d, row.D, 9);
        Assert.Equal(Math.Max(WoodArmer.SteelPerMeter(row.MdBottomX, h, d, concrete), row.AsMinBottom), row.AsBottomX, 9);
        var expected = Q * L / 4 / (0.9 * d) / (0.3 * 0.7 * concrete.Fctm / 1.4);
        if (along)
            Assert.Equal(expected, row.InterfaceUtilization, 0.10 * expected);
        else
            Assert.True(row.InterfaceUtilization < 0.3 * expected, $"{row.InterfaceUtilization} / {expected}");
        Assert.True(row.MeshOk);
    }

    [Fact]
    public void Shear_is_not_checked_inside_a_support_beam_split_off_the_mesh()
    {
        // Mesma laje biapoiada de 4 m, agora sobre vigas de 60 cm de largura nas duas bordas, cada uma partida em y = 0,75 m,
        // fora dos nós da malha de 0,5 m. A casca junto ao apoio tem o centro a 0,25 m do eixo, dentro da viga: a cortante
        // dela não é a da laje, e governa a casca seguinte, a 0,75 m (V = q·(L/2 − x), Martha, Análise de Estruturas, 2. ed.,
        // 2017, cap. 3). Antes, a borda da casca que cruzava a divisão das duas barras não contava como apoio.
        const double L = 4, B = 2, Factor = 1;
        var (m, q) = Slab(L, B);
        m.RemoveCombinations(_ => true);
        m.AddCombination("ELU", (q, Factor));
        var id = 1;
        var beam = new Section("viga", 0.1, 1e-10, 1e-10, 1e-10) { Bounds = new SectionBounds(-0.3, 0.3, -0.25, 0.25) };
        foreach (var x in new[] { 0.0, L })
        {
            var edge = new List<Node>();
            for (var y = 0.0; y <= B + 1e-9; y += 0.5)
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
                edge.Add(n);
            }

            var split = m.AddNode(id++, x, 0.75, 0);
            m.AddMember(new Member(id++, edge[0], split, beam, C30));
            m.AddMember(new Member(id++, split, edge[^1], beam, C30));
        }

        var row = Assert.Single(SlabChecks.Flexure(m, Run(m)));
        Assert.True(row.Ok, row.Error);
        var vrd1 = SlabShear.VRd1(1, row.D, row.AsMinBottom, new ConcreteDesignParameters(30));
        var expected = Factor * Q * (L / 2 - 0.75) / vrd1;
        // O nó da divisão entorta a malha junto a ele: a cortante ajustada fica até 10 % abaixo; a da casca de dentro da viga
        // daria Q·(L/2 − 0,25), 40 % acima.
        Assert.InRange(row.ShearUtilization, 0.88 * expected, 1.05 * expected);
    }

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(0.5, 0.0)]
    [InlineData(1.0, 0.2)]
    public void Negative_moment_at_the_support_does_not_depend_on_the_mesh(double mesh, double beam)
    {
        // Dois painéis quadrados contínuos: por simetria, cada um é a placa com um lado engastado e três apoiados,
        // M = −0,084·q·a² no engaste (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2. ed., 1959, cap. 6,
        // placas com um lado engastado, b/a = 1). No centro da casca de 1 m, a 0,5 m do apoio, saía 47% menor.
        const double A = 6;
        var m = new StructuralModel();
        var id = 1;
        foreach (var (plate, x0) in new[] { (1, 0.0), (2, A) })
            m.SetPlate(new Plate(plate, [new(x0, 0, 0), new(x0 + A, 0, 0), new(x0 + A, A, 0), new(x0, A, 0)], 0.10, C30, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
        var line = new List<Node>();
        for (var x = 0.0; x <= 2 * A + 1e-9; x += mesh)
        {
            for (var y = 0.0; y <= A + 1e-9; y += mesh)
            {
                if (x % A > 1e-9 && y % A > 1e-9)
                    continue;
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [true, true, true, false, false, true]));
                if (Math.Abs(x - A) < 1e-9)
                    line.Add(n);
            }
        }

        // Viga de largura b na linha do meio: o momento vale na face dela, e não no eixo.
        var section = new Section("viga", 0.1, 1e-10, 1e-10, 1e-10) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
        for (var i = 1; i < line.Count; i++)
            m.AddMember(new Member(i, line[i - 1], line[i], beam > 0 ? section : new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -2.5));
        q.Add(new PlatePressure(2, -2.5));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));

        var rows = SlabChecks.Flexure(m, Run(m));
        Assert.All(rows, r =>
        {
            Assert.True(r.Ok, r.Error);
            var axis = -0.084 * 2.5 * A * A;
            if (beam == 0)
                Assert.Equal(axis, r.MdTopX, 0.02 * -axis);
            else
                Assert.InRange(r.MdTopX, 0.94 * axis, 0.88 * axis);
        });
    }

    // Placa quadrada de lado A com três lados apoiados e o lado y = A livre.
    private static void AddFreeEdgeSlab(StructuralModel m, int id, double x0, double thickness, double mesh, double pressure, LoadCase q)
    {
        const double A = 6;
        m.SetPlate(new Plate(id, [new(x0, 0, 0), new(x0 + A, 0, 0), new(x0 + A, A, 0), new(x0, A, 0)], thickness, C30, mesh) { LocalAxisX = new Vector3(1, 0, 0) });
        var n = id * 1000;
        for (var x = 0.0; x <= A + 1e-9; x += mesh)
        for (var y = 0.0; y <= A + 1e-9; y += mesh)
        {
            if (x < 1e-9 || x > A - 1e-9 || y < 1e-9)
                m.AddSupport(new Support(m.AddNode(n++, x0 + x, y, 0), [true, true, true, false, false, true]));
        }

        // O cálculo do Editor pede ao menos uma barra: um pendural sem carga.
        var foot = m.AddNode(n, x0, 0, -1);
        m.AddSupport(new Support(foot, [true, true, true, false, false, false]));
        m.AddMember(new Member(id, foot, m.GetNode(id * 1000), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        q.Add(new PlatePressure(id, -pressure));
    }

    [Theory]
    [InlineData(0.5, 0.03)]
    [InlineData(0.25, 0.015)]
    public void Free_edge_moment_matches_the_closed_solution(double mesh, double tolerance)
    {
        // Três lados apoiados e um livre, b/a = 1: M = 0,112·q·a² no meio da borda livre (Timoshenko e Woinowsky-Krieger,
        // Theory of Plates and Shells, 2. ed., 1959, cap. 6, ν = 0,3). Lido no centro da casca, a meia malha da borda.
        var m = new StructuralModel();
        var q = new LoadCase("Q");
        AddFreeEdgeSlab(m, 1, 0, 0.20, mesh, 10, q);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        var row = Assert.Single(SlabChecks.Flexure(m, Run(m)));
        Assert.Equal(0.112 * 10 * 36, row.MdBottomX, tolerance * 0.112 * 10 * 36);
        Assert.True(row.MeshOk);
    }

    [Fact]
    public void A_slab_beyond_its_thickness_fails_without_hiding_the_others()
    {
        // Md ≈ 40 kN·m/m. h = 9 cm: x/d não cabe e nem a armadura de compressão trabalharia (antes a exceção derrubava
        // todas as lajes). h = 11 cm: x passa de 0,45·d e pede armadura de compressão (antes saía "atende"). h = 20 cm passa.
        var m = new StructuralModel();
        var q = new LoadCase("Q");
        AddFreeEdgeSlab(m, 1, 0, 0.09, 0.5, 10, q);
        AddFreeEdgeSlab(m, 2, 10, 0.11, 0.5, 10, q);
        AddFreeEdgeSlab(m, 3, 20, 0.20, 0.5, 10, q);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        var rows = SlabChecks.Flexure(m, Run(m)).ToDictionary(r => r.Plate);
        Assert.Contains("14.6.4.3", rows[1].Error);
        Assert.True(rows[2].Ok);
        Assert.True(rows[2].NeedsCompressionSteel);
        Assert.False(rows[2].MeshOk);
        Assert.True(rows[3].MeshOk);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.3)] // 15.7.3 na análise: a flecha elástica volta à rigidez integral (bordas em apoios, sem viga)
    public void Service_deflection_and_cracks_of_a_one_way_slab(double stiffness)
    {
        // Laje biapoiada de 4 m com as bordas y = 0 e y = B livres: a maior flecha é a da borda livre, que flete como viga
        // (sem a restrição de Poisson da flexão cilíndrica), 5·q·L⁴/(384·E·I) com I = h³/12 por metro (Timoshenko e
        // Woinowsky-Krieger, 2. ed., 1959, cap. 1; no meio seria D = E·h³/(12(1 − ν²)), 4 % menor). A correção por Branson, a fluência e wk são as funções já conferidas de
        // BeamDeflection e BeamCracking com a malha adotada; limite ℓ/250 (Tabela 13.3) e 0,3 mm na CAA II (Tabela 13.4).
        const double L = 4, B = 4;
        var (m, q) = Slab(L, B);
        m.SetPlate(m.Plates.First() with { StiffnessFactor = stiffness });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            }
        }

        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        m.AddCombination(new LoadCombination("QP", [(q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });

        var set = Run(m);
        var row = Assert.Single(SlabChecks.Serviceability(m, set));
        Assert.Null(row.Error);
        var beam = 5 * 0.4 * Q * Math.Pow(L, 4) / (384 * E * H * H * H / 12);
        Assert.Equal(beam, row.ElasticDeflection, 0.03 * beam);
        Assert.InRange(row.MaQuasiPermanent, 0.95 * 0.4 * Q * L * L / 8, 1.02 * 0.4 * Q * L * L / 8);
        Assert.True(row.StiffnessFactor >= 1);
        Assert.Equal(row.ElasticDeflection * row.StiffnessFactor * (1 + row.CreepFactor), row.Deflection, 12);
        Assert.Equal((L / 250, 0.0003), (row.DeflectionLimit, row.WkLimit));
        Assert.True(row.Wk >= 0 && row.Wk < 0.001);
    }

    [Fact]
    public void Service_deflection_does_not_count_the_shortening_of_the_columns()
    {
        // A laje do teste acima, agora sobre pilares de 3 m em cada nó das bordas apoiadas, com área proporcional à faixa
        // de cada um: todos encurtam quase o mesmo (R·L/(E·A) ≈ 2,2 mm, mais que a flecha). A flecha da laje é a de antes,
        // 5·q·L⁴/(384·E·I) (Timoshenko e Woinowsky-Krieger, 2. ed., 1959, cap. 1), medida a partir dos topos dos pilares.
        const double L = 4, B = 4, A = 2e-4;
        var (m, q) = Slab(L, B);
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, false, false, false, false]));
                var foot = m.AddNode(1000 + id, x, y, -3);
                m.AddSupport(Support.Fixed(foot));
                var area = y is 0 or B ? A / 2 : A;
                m.AddMember(new Member(1000 + id, foot, n, new Section("pilar", area, 1e-10, 1e-10, 1e-10), C30));
            }
        }

        m.AddCombination(new LoadCombination("QP", [(q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });

        var set = Run(m);
        var row = Assert.Single(SlabChecks.Serviceability(m, set));
        Assert.Null(row.Error);
        var beam = 5 * 0.4 * Q * Math.Pow(L, 4) / (384 * E * H * H * H / 12);
        var shortening = 0.4 * Q * L / 2 * 0.5 * 3 / (E * A);
        Assert.True(shortening > 1.5 * beam);
        // A reação da placa ao longo da borda não é uniforme (cantos), e os topos não descem todos igual: 8 % de folga.
        Assert.Equal(beam, row.ElasticDeflection, 0.08 * beam);
        Assert.Equal(L / 250, row.DeflectionLimit);
    }

    [Fact]
    public void Cantilever_slab_deflection_limit_doubles_the_span()
    {
        // Laje em balanço de 1,5 m, engastada numa viga apoiada nas pontas: só uma borda apoiada. NBR 6118:2023, Tabela 13.3:
        // no balanço, o vão equivalente é o dobro do comprimento, limite 2·1,5/250 = 12 mm.
        const double C = 1.5, B = 3;
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(C, 0, 0), new(C, B, 0), new(0, B, 0)], H, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        var edge = new List<Node>();
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            var n = m.AddNode(edge.Count + 1, 0, y, 0);
            m.AddSupport(Support.Fixed(n));
            edge.Add(n);
        }

        var beam = new Section("viga", 0.12, 1e-3, 1e-3, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.3, 0.3) };
        for (var i = 1; i < edge.Count; i++)
            m.AddMember(new Member(i, edge[i - 1], edge[i], beam, C30));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        m.AddCombination(new LoadCombination("QP", [(q, 0.5)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });

        var row = Assert.Single(SlabChecks.Serviceability(m, Run(m)));
        Assert.Null(row.Error);
        Assert.Equal(2 * C, row.Lx, 9);
        Assert.Equal(2 * C / 250, row.DeflectionLimit, 12);

        // Com 5 vezes a carga o balanço fissura em cima. Antes só o momento positivo contava: a flecha saía com a rigidez
        // integral e a fissura, zero. M no engaste = p·C²/2 na face da viga (10 cm do eixo); wk pelas funções já conferidas.
        q.Add(new PlatePressure(1, -4 * Q));
        var set = Run(m);
        var cracked = Assert.Single(SlabChecks.Serviceability(m, set));
        Assert.Null(cracked.Error);
        var face = 0.6 * 5 * Q * (C - 0.1) * (C - 0.1) / 2;
        Assert.Equal(face, cracked.MaFrequent, 0.12 * face);
        Assert.True(cracked.StiffnessFactor > 1.05 && cracked.Wk > 0, $"{cracked}");
    }

    [Theory]
    [InlineData(0.09, 1.45, false)]
    [InlineData(0.10, 1.45, true)]
    [InlineData(0.12, 1.35, true)]
    [InlineData(0.20, 1.00, true)]
    public void Cantilever_slab_forces_carry_gamma_n(double h, double gammaN, bool thickEnough)
    {
        // NBR 6118:2023, 13.2.4.1 e Tabela 13.2: γn = 1,95 − 0,05·h (h em cm) em todos os esforços do balanço, e h ≥ 10 cm.
        // Balanço de 1,2 m sob q: Md = γn·1,4·q·C²/2 no eixo da viga, armado pela face dela (conta própria pela estática;
        // Martha, Análise de Estruturas, 2. ed., 2017, cap. 3). A cortante leva o mesmo γn.
        const double C = 1.2;
        var (m, _) = Balcony(C, h);
        var row = Assert.Single(SlabChecks.Flexure(m, Run(m)));
        Assert.True(row.Ok, row.Error);
        Assert.Equal(gammaN, row.GammaN, 9);
        Assert.Equal(0.10, row.MinimumThickness, 9);
        Assert.Equal(thickEnough, row.ThicknessOk);
        Assert.Equal(thickEnough, row.MeshOk);
        Assert.Equal(gammaN > 1, Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Redo.Contains("(sacadas)")).Applies(m)); // aviso ao abrir
        var face = gammaN * 1.4 * Q * (C - 0.1) * (C - 0.1) / 2;
        Assert.Equal(face, -row.MdTopX, 0.12 * face);
        var shear = gammaN * 1.4 * Q * (C - 0.1) / SlabShear.VRd1(1, row.D, row.AsTopX, new ConcreteDesignParameters(30));
        Assert.InRange(row.ShearUtilization, 0.6 * shear, 1.05 * shear);
    }

    [Fact]
    public void Slab_with_another_support_is_not_an_overhang()
    {
        const double C = 1.2, B = 3, h = 0.12;
        double GammaN(Action<StructuralModel> change)
        {
            var (m, _) = Balcony(C, h);
            change(m);
            return SlabChecks.Flexure(m, Run(m))[0].GammaN;
        }

        var beam = new Section("viga", 0.12, 1e-3, 1e-3, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.3, 0.3) };
        Assert.Equal(1, GammaN(m => m.AddSupport(new Support(m.AddNode(50, C, 0, 0), [false, false, true, false, false, false])))); // apoio na ponta
        Assert.Equal(1, GammaN(m => m.AddMember(new Member(50, m.GetNode(1), m.AddNode(50, C, 0, 0), beam, C30)))); // sobre viga em balanço
        Assert.Equal(1.35, GammaN(m => m.AddMember(new Member(50, m.AddNode(50, C, 0, 0), m.AddNode(51, C, B, 0), beam, C30)))); // só a viga de ponta

        Assert.Equal(1, GammaN(m => // viga que cruza a laje, com os apoios fora dela
        {
            var (a, b) = (m.AddNode(50, C - 0.08, -0.5, 0), m.AddNode(51, C - 0.08, B + 0.5, 0));
            m.AddSupport(Support.Fixed(a));
            m.AddSupport(Support.Fixed(b));
            m.AddMember(new Member(50, a, b, beam, C30));
        }));

        // Laje de duas placas com uma viga em cada extremo: cada uma tem uma borda apoiada só, e nenhuma é balanço.
        Assert.Equal(1, GammaN(m => Next(m, C, 2 * C, 2 * C)));
        // Sacada ao lado, na mesma viga: as duas em balanço.
        Assert.Equal(1.35, GammaN(m =>
        {
            m.SetPlate(new Plate(2, [new(0, B, 0), new(C, B, 0), new(C, 2 * B, 0), new(0, 2 * B, 0)], h, C30, 0.4) { LocalAxisX = new Vector3(1, 0, 0) });
            var end = m.AddNode(60, 0, 2 * B, 0);
            m.AddSupport(Support.Fixed(end));
            m.AddMember(new Member(60, m.Nodes.Single(n => Math.Abs(n.Y - B) < 1e-9 && n.X == 0), end, beam, C30));
        }));

        void Next(StructuralModel m, double from, double to, double support)
        {
            m.SetPlate(new Plate(2, [new(from, 0, 0), new(to, 0, 0), new(to, B, 0), new(from, B, 0)], h, C30, 0.4) { LocalAxisX = new Vector3(1, 0, 0) });
            var (a, b) = (m.AddNode(60, support, 0, 0), m.AddNode(61, support, B, 0));
            m.AddSupport(Support.Fixed(a));
            m.AddSupport(Support.Fixed(b));
            m.AddMember(new Member(60, a, b, beam, C30));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Overhang_of_a_plate_that_runs_past_its_beam_carries_gamma_n(bool propped)
    {
        // Placa única de 4,2 × 3 m e 12 cm sobre vigas em x = 0 e x = 3: o trecho de 1,2 m além da viga é balanço (Tabela 13.2,
        // γn = 1,35) e o vão não. M na face da viga = γn·1,4·q·1,1²/2 (estática). Com um apoio na ponta deixa de ser balanço.
        const double L = 3, C = 1.2, B = 3;
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(L + C, 0, 0), new(L + C, B, 0), new(0, B, 0)], 0.12, C30, 0.3) { LocalAxisX = new Vector3(1, 0, 0) });
        var beam = new Section("viga", 0.12, 1e-3, 1e-3, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.3, 0.3) };
        var id = 1;
        foreach (var x in new[] { 0.0, L })
            for (var i = 0; i <= 6; i++, id++)
            {
                m.AddSupport(Support.Fixed(m.AddNode(id, x, i * 0.5, 0)));
                if (i > 0)
                    m.AddMember(new Member(id, m.GetNode(id - 1), m.GetNode(id), beam, C30));
            }

        if (propped)
            m.AddSupport(new Support(m.AddNode(50, L + C, B / 2, 0), [false, false, true, false, false, false]));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));

        var row = Assert.Single(SlabChecks.Flexure(m, Run(m)));
        Assert.True(row.Ok, row.Error);
        Assert.Equal(propped ? 1 : 1.35, row.GammaN, 9);
        if (propped)
            return;
        var face = 1.35 * 1.4 * Q * 1.1 * 1.1 / 2;
        Assert.Equal(face, -row.MdTopX, 0.15 * face);
        Assert.True(row.MdBottomX < 1.4 * Q * L * L / 8); // o vão segue sem o fator
    }

    [Theory]
    [InlineData("nada", 1.35)]
    [InlineData("viga", 1)]
    [InlineData("parede", 1)]
    [InlineData("guarda-corpo", 1.35)]
    public void Balcony_that_continues_another_slab_without_a_beam_carries_gamma_n(string tip, double gammaN)
    {
        // Sala de 3 × 3 m sobre vigas em x = 0 e x = 3 e sacada de 1,2 m e 12 cm noutra placa, que começa 0,2 m além da viga,
        // presa só na laje da sala. Tabela 13.2: γn = 1,35. Na raiz da placa da sacada, M = γn·1,4·q·C²/2 (estática).
        const double L = 3, C = 1.2, B = 3, Root = L + 0.2;
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(Root, 0, 0), new(Root, B, 0), new(0, B, 0)], 0.12, C30, 0.2) { LocalAxisX = new Vector3(1, 0, 0) });
        m.SetPlate(new Plate(2, [new(Root, 0, 0), new(Root + C, 0, 0), new(Root + C, B, 0), new(Root, B, 0)], 0.12, C30, 0.2) { LocalAxisX = new Vector3(1, 0, 0) });
        var beam = new Section("viga", 0.12, 1e-3, 1e-3, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.3, 0.3) };
        var id = 1;
        foreach (var x in tip == "viga" ? new[] { 0.0, L, Root + C } : [0.0, L])
            for (var i = 0; i <= 6; i++, id++)
            {
                m.AddSupport(Support.Fixed(m.AddNode(id, x, i * 0.5, 0)));
                if (i > 0)
                    m.AddMember(new Member(id, m.GetNode(id - 1), m.GetNode(id), beam, C30));
            }

        if (tip is "parede" or "guarda-corpo")
        {
            var z = tip == "parede" ? -2.8 : 1.1;
            m.SetPlate(new Plate(3, [new(Root + C, 0, z), new(Root + C, B, z), new(Root + C, B, 0), new(Root + C, 0, 0)], 0.12, C30, 0.4) { Kind = PlateKind.Wall });
        }

        Assert.Equal(gammaN > 1, SlabChecks.Overhangs(m, m.Plates.Single(p => p.Id == 2)).Count > 0);
        Assert.Equal(gammaN > 1, SlabChecks.Overhangs(m, m.Plates.Single(p => p.Id == 1)).Count > 0); // os 0,2 m além da viga
        Assert.Equal(gammaN > 1, Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Pr == 1746).Applies(m)); // aviso ao abrir
        if (tip != "nada")
            return;
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        q.Add(new PlatePressure(2, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        var row = SlabChecks.Flexure(m, Run(m)).Single(r => r.Plate == 2);
        Assert.True(row.Ok, row.Error);
        Assert.Equal(gammaN, row.GammaN, 9);
        var root = gammaN * 1.4 * Q * C * C / 2;
        Assert.InRange(-row.MdTopX, 0.8 * root, 1.1 * root); // lido no centro da primeira casca, a 10 cm da raiz: (1,1/1,2)² = 0,84
    }

    [Fact]
    public void Balcony_held_only_by_a_wall_is_an_overhang()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(1.2, 0, 3), new(1.2, 3, 3), new(0, 3, 3)], 0.12, C30, 0.4));
        Assert.Empty(SlabChecks.Overhangs(m, m.Plates.Single())); // solta
        Plate Wall(int id, double x) => new(id, [new(x, 0, 0), new(x, 3, 0), new(x, 3, 3), new(x, 0, 3)], 0.15, C30, 0.4) { Kind = PlateKind.Wall };
        m.SetPlate(Wall(2, 0));
        Assert.Single(SlabChecks.Overhangs(m, m.Plates.Single(p => p.Id == 1)));
        m.SetPlate(Wall(3, 1.2)); // parede dos dois lados
        Assert.Empty(SlabChecks.Overhangs(m, m.Plates.Single(p => p.Id == 1)));
    }

    // Laje em balanço de C × 3 m sobre uma viga presa em nós a cada 0,5 m, com 1,4·q.
    private static (StructuralModel Model, LoadCase Load) Balcony(double c, double h)
    {
        const double B = 3;
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(c, 0, 0), new(c, B, 0), new(0, B, 0)], h, C30, 0.4) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0) });
        var beam = new Section("viga", 0.12, 1e-3, 1e-3, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.3, 0.3) };
        for (var i = 0; i <= 6; i++)
        {
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, 0, i * 0.5, 0)));
            if (i > 0)
                m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), beam, C30));
        }

        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        return (m, q);
    }

    [Fact]
    public void Slab_deflection_after_the_wall_discounts_only_the_self_weight()
    {
        // Tabela 13.3: com o limite ℓ/500 no critério vale o menor entre ele e 10 mm. A flecha depois da parede é a total menos
        // a imediata do peso próprio sozinho, sem fissuração: aqui 25·h de uma laje biapoiada de 4 m, 5·g·L⁴/(384·E·I).
        const double L = 4, B = 4;
        var (m, q) = Slab(L, B);
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        var g = new LoadCase("PP", includeSelfWeight: true);
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("QP", [(g, 1), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(g, 1), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        {
            Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SlabDeflection] = "300", [ConcreteCriteriaKeys.SlabWallDeflection] = "500" },
        });
        var row = Assert.Single(SlabChecks.Serviceability(m, Run(m)));
        Assert.Null(row.Error);
        var own = 5 * C30.UnitWeight * H * Math.Pow(L, 4) / (384 * E * H * H * H / 12);
        Assert.Equal(row.Deflection - own, row.WallDeflection!.Value, 0.04 * own);
        Assert.Equal((L / 300, 0.008), (row.DeflectionLimit, row.WallLimit));
        Assert.Equal(row.Deflection <= L / 300 && row.WallDeflection <= 0.008 && row.Wk <= row.WkLimit, row.Ok);
        Assert.Contains("depois da parede", SlabChecks.ServiceText(row));

        // Contraflecha (Tabela 13.3, nota): múltiplo de 5 mm que falta para o limite, sem mexer na flecha depois da parede. E o αf
        // digitado no lugar do de 17.3.2.1.2: a total é a imediata vezes (1 + αf).
        SlabServiceRow With(params (string Key, string Value)[] options)
        {
            m.SetDesignCriterion(m.DesignCriteria.Single() with { Options = options.ToDictionary(o => o.Key, o => o.Value) });
            return Assert.Single(SlabChecks.Serviceability(m, Run(m)));
        }

        var limit = Math.Floor(L / (0.75 * row.Deflection)); // reprova por um quarto da flecha
        var (none, camber) = (With((ConcreteCriteriaKeys.SlabDeflection, $"{limit}")), With((ConcreteCriteriaKeys.SlabDeflection, $"{limit}"), (ConcreteCriteriaKeys.SlabCamber, "true"), (ConcreteCriteriaKeys.SlabWallDeflection, "500")));
        Assert.False(none.DeflectionOk);
        Assert.Equal((row.Deflection, 0.005), (camber.Deflection, camber.Camber));
        Assert.True(camber.DeflectionOk);
        Assert.Equal(row.WallDeflection, camber.WallDeflection);
        Assert.Contains("contraflecha de 5 mm", SlabChecks.ServiceText(camber));
        var typed = With((ConcreteCriteriaKeys.FixedCreep, "2.5"));
        Assert.Equal(row.Deflection / (1 + row.CreepFactor) * 3.5, typed.Deflection, 9);
    }

    [Fact]
    public void Prestressed_slab_stresses_at_transfer_and_in_service()
    {
        // Faixa biapoiada de 4 m, h = 0,16: G = peso próprio (25·0,16 = 4 kN/m²), P = carga equivalente dos cabos (4 kN/m²
        // para cima, aqui dada à mão; o cabo do registro só marca o caso, com força desprezível). Ato: 1,1·P + G = 0,4 kN/m²
        // para cima, M = −0,4·16/8 = −0,8 kN·m/m. Quase permanente G + P com 25 % de perdas progressivas: 4 − 3 = 1 kN/m²
        // para baixo, M = 2 kN·m/m. σ = ±6M/h² (NBR 6118:2023, 17.2.4.3.2 e 17.2.4.4).
        const double L = 4, B = 2;
        var (m, _) = Slab(L, B);
        m.SetPlate(m.Plates.Single() with
        {
            Tendons = [new SlabTendon("C1", [new(0, 1, 0), new(L, 1, 0)], [0, 0], 1e-6, "P")
                { LongTermLosses = 0.25, Prestressing = PrestressLevel.Limited, TransferAge = 7 }],
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
            {
                var n = m.AddNode(id++, x, y, 0);
                m.AddSupport(new Support(n, [x == 0, true, true, false, false, false]));
            }
        }

        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        var g = new LoadCase("G", includeSelfWeight: true);
        var p = new LoadCase("P");
        p.Add(new PlatePressure(1, 4));
        m.AddLoadCase(g);
        m.AddLoadCase(p);
        m.AddCombination(new LoadCombination("QP", [(g, 1.0), (p, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });

        var set = Run(m);
        var rows = SlabChecks.Prestressed(m, set);
        var transfer = rows.Single(r => r.Combination == "ato");
        Assert.Equal(6 * 0.8 / (H * H), transfer.Check.Top, 0.05 * 6 * 0.8 / (H * H)); // topo tracionado no meio do vão
        var service = rows.Single(r => r.Combination == "QP");
        Assert.Equal(6 * 2.0 / (H * H), service.Check.Bottom, 0.05 * 6 * 2.0 / (H * H));
        Assert.Equal(0.45 * 30_000, service.Check.CompressionLimit, 6); // laje sem viga: lisa, ELS-F só na frequente
        Assert.True(transfer.Ok && service.Ok);

        // Flecha na quase permanente: 1 kN/m² líquido na faixa biapoiada de 4 m, 5qL⁴/(384·E·h³/12) (placa em flexão
        // cilíndrica: vezes 1 − ν², com bordas livres fica entre as duas), vezes (1 + φ) da Tabela 8.1 com h = 16 cm, 70 % e
        // 30 dias (17.3.2.1.3); ℓ = menor lado sem pilares, limite ℓ/250.
        var deflection = Assert.Single(SlabChecks.PrestressedDeflection(m, set));
        var beam = 5 * 1.0 * Math.Pow(L, 4) / (384 * E * H * H * H / 12);
        Assert.InRange(deflection.Elastic, 0.9 * beam, 1.05 * beam);
        var phi = Reacao.Codes.Concrete.ConcreteCreep.Coefficient(30, 70, 16, 30);
        Assert.Equal(phi, deflection.Creep, 12);
        Assert.Equal(1, deflection.Stiffness, 12); // sem fissura: rigidez bruta
        Assert.Equal(deflection.Elastic * (1 + phi), deflection.Deflection, 12);
        Assert.Equal(B / 250, deflection.Limit, 12);
        Assert.True(deflection.Uncracked);
    }

    [Fact]
    public void Prestressed_slab_at_ultimate_moves_the_isostatic_moment_to_the_tendons()
    {
        // Faixa biapoiada de 4 × 2 m, q = 10 kN/m²: no meio M = q·x·(L − x)/2 por metro na largura de 2 m. Dois cabos retos
        // de 150 kN e 1,4 cm² a 5 cm abaixo do plano médio (dp = 0,13): Miso = Σ P·e = −15 kN·m. Com o caso dos cabos na
        // combinação com γp = 1,2, o isostático sai do momento e, na viga isostática, não há hiperestático: Md volta a M, e
        // os cabos entram como força resistente (NBR 6118:2023, 17.2.2).
        const double L = 4, B = 2, P = 150, Ap = 1.4e-4;
        var (m, q) = Slab(L, B);
        m.SetPlate(m.Plates.Single() with
        {
            Tendons = [.. new[] { 0.5, 1.5 }.Select(y => new SlabTendon($"C{y}", [new(0, y, 0), new(L, y, 0)], [-0.05, -0.05], P, "P") { Area = Ap })],
        });
        var id = 1;
        for (var y = 0.0; y <= B + 1e-9; y += 0.5)
        {
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        var post = m.AddNode(100, 0, 0, -1);
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        var p = new LoadCase("P");
        m.AddLoadCase(p);
        m.AddCombination(new LoadCombination("ELU2", [(q, 1.0), (p, 1.2)]) { Kind = CombinationKind.UltimateNormal });
        var rows = SlabChecks.PrestressedUltimate(m, Run(m));
        var plain = rows.Single(r => r.Combination == "ELU" && r.Direction == 'x' && !r.Top);
        var withP = rows.Single(r => r.Combination == "ELU2" && r.Direction == 'x' && !r.Top);
        Assert.Equal(B, plain.Width, 9);
        Assert.Equal(Q * plain.Station * (L - plain.Station) / 2 * B, plain.Md, 0.03 * Q * L * L / 8 * B);
        Assert.Equal(-2 * P * 0.05, withP.Miso, 9);
        Assert.Equal(plain.Md, withP.Md, 0.03 * 1.2 * 2 * P * 0.05);
        Assert.Equal(2 * Ap, withP.Ap, 12);
        var sigmaPd = PrestressedSlabFlexure.SigmaPd(false, P / Ap, PrestressedSlabFlexure.UnbondedIncrease(30, 2 * Ap, B, 0.13, double.PositiveInfinity), 0.9 * 1_900_000);
        Assert.Equal(sigmaPd, withP.Result.SigmaPd, 6);
        Assert.Equal((0.13, double.PositiveInfinity), (Math.Round(withP.Dp, 9), withP.Span));
        Assert.True(withP.Ok);
        Assert.Equal(plain.AsPerMeter, withP.AsPerMeter, 0.03 * plain.AsPerMeter);

        // Malha gravada por baixo em x menor que a passiva necessária: a faixa não atende (antes, "atende" igual).
        // φ5 no espaçamento que dá metade da As da faixa.
        var spacing = Math.PI * 0.005 * 0.005 / 4 * B / (0.5 * plain.Result.As);
        m.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.005, spacing) }];
        var meshed = SlabChecks.PrestressedUltimate(m, Run(m)).Single(r => r.Combination == "ELU" && r.Direction == 'x' && !r.Top);
        Assert.Equal(0.5 * plain.Result.As, meshed.AdoptedAs!.Value, 9);
        Assert.True(meshed.Result.Ok);
        Assert.False(meshed.Ok);
    }

    [Fact]
    public void Partial_prestress_checks_crack_width_with_the_tendon_force()
    {
        // Faixa biapoiada 4 × 2 sobre viga (não é lisa), protensão parcial: ELS-W na frequente (Tabela 13.4, wk ≤ 0,2 mm). Dois
        // cabos retos de 150 kN a 5 cm abaixo do meio: N ≈ −300 kN e M = q·x·(L − x)/2·B − 15 kN·m na faixa; σs no estádio II
        // com N (17.3.3.2). Sem os cabos (força desprezível) a mesma passiva fica mais tracionada.
        StructuralModel Build(double force)
        {
            const double L = 4, B = 2;
            var (m, q) = Slab(L, B);
            m.SetPlate(m.Plates.Single() with
            {
                Tendons = [.. new[] { 0.5, 1.5 }.Select(y => new SlabTendon($"C{y}", [new(0, y, 0), new(L, y, 0)], [-0.05, -0.05], force, "P") { Area = 1.4e-4 })],
            });
            var id = 1;
            for (var y = 0.0; y <= B + 1e-9; y += 0.5)
            {
                foreach (var x in new[] { 0.0, L })
                    m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
            }

            m.AddMember(new Member(100, m.GetNode(1), m.GetNode(3), new Section("viga", 1e-4, 1e-10, 1e-10, 1e-10), C30)
                { Design = new MemberDesign { Role = MemberRole.Beam } });
            var p = new LoadCase("P");
            m.AddLoadCase(p);
            m.AddCombination(new LoadCombination("FREQ", [(q, 1.0), (p, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
            return m;
        }

        var model = Build(150);
        var row = SlabChecks.PrestressedCracking(model, Run(model)).Where(r => r.Direction == 'x' && !r.Top).MaxBy(r => r.M)!;
        Assert.Equal(-300, row.N, 0.03 * 300);
        Assert.Equal(Q * row.Station * (4 - row.Station) / 2 * 2 - 15, row.M, 0.03 * Q * 16 / 8 * 2);
        Assert.Equal(0.2e-3, row.WkLimit);
        Assert.True(row.SteelStress > 0 && row.Wk > 0);
        var bare = Build(1e-6);
        var plain = SlabChecks.PrestressedCracking(bare, Run(bare)).Where(r => r.Direction == 'x' && !r.Top).MaxBy(r => r.M)!;
        Assert.True(plain.SteelStress / plain.As > row.SteelStress / row.As);

        // Malha adotada (formato 34): φ 12,5 c/ 10 por baixo em x passa a ser a armadura da conta, π·0,0125²/4/0,10 por metro.
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.0125, 0.10) }];
        var adopted = SlabChecks.PrestressedCracking(model, Run(model)).Where(r => r.Direction == 'x' && !r.Top).MaxBy(r => r.M)!;
        Assert.Equal(Math.PI * 0.0125 * 0.0125 / 4 / 0.10 * 2, adopted.As, 9);
        Assert.Equal((0.0125, (double?)0.10), (adopted.Diameter, adopted.Spacing));
        Assert.Equal((0.010, (double?)null), (row.Diameter, row.Spacing));
    }

    [Fact]
    public void Column_and_middle_strips_follow_figure_14_9()
    {
        // Filas de pilares em 2 e 8 numa laje de 0 a 10: ℓ/4 = 1,5 entre elas; na borda até 2 m, limitado a 1,5 (NBR 6118:2023,
        // 14.7.8, Figura 14.9). Sobra faixa central na borda, no meio e na outra borda.
        Assert.Equal([(0, 0.5, "central"), (0.5, 3.5, "pilar"), (3.5, 6.5, "central"), (6.5, 9.5, "pilar"), (9.5, 10, "central")],
            SlabChecks.Strips([2, 8, 8.001], 0, 10));
        Assert.Equal([(0, 10, "laje")], SlabChecks.Strips([], 0, 10));
    }

    [Fact]
    public void Prestressed_flat_slab_is_designed_in_column_and_middle_strips()
    {
        // Laje lisa 4 × 4 com pilar no centro e um cabo pela fila do pilar: em x, faixa de pilar 1,5 a 2,5 (ℓ/4 de cada lado)
        // com o cabo, e duas centrais sem ele; o momento negativo sobre o pilar concentra-se na faixa do pilar.
        var m = FlatSlab(p => p with
        {
            Tendons = [new SlabTendon("C1", [new(0, 2, 0), new(4, 2, 0)], [0, 0], 1, "P") { Area = 1e-4 }],
        });
        m.AddLoadCase(new LoadCase("P"));
        var rows = SlabChecks.PrestressedUltimate(m, Run(m)).Where(r => r.Direction == 'x' && r.Combination == "ELU").ToList();
        var column = rows.Single(r => r.Strip == "pilar" && r.Top);
        Assert.Equal((1.5, 2.5), (column.From, column.To));
        Assert.Equal(1.0, column.Width, 9);
        var middle = rows.Where(r => r.Strip == "central" && r.Top).ToList();
        Assert.Equal(2, middle.Count);
        Assert.True(column.Md / column.Width > middle.Max(r => r.Md / r.Width));
    }

    [Fact]
    public void Prestressed_ultimate_negative_moment_is_taken_from_the_column_face_out()
    {
        // Laje lisa 4 × 4, pilar 30 × 30 no centro, malha de 0,10 m: filas de cascas a menos de 15 cm do eixo do pilar ficam
        // dentro dele. O momento negativo da faixa de pilar vale da face para fora, como nas tensões de serviço (a seção de
        // dimensionamento junto ao apoio é a face, 14.6.3); dentro do pilar a conta pediria armadura a mais.
        var m = FlatSlab(p => p with
        {
            MeshSize = 0.10,
            Tendons = [new SlabTendon("C1", [new(0, 2, 0), new(4, 2, 0)], [0, 0], 1, "P") { Area = 1e-4 }],
        });
        m.AddLoadCase(new LoadCase("P"));
        var rows = SlabChecks.PrestressedUltimate(m, Run(m)).Where(r => r.Direction == 'x' && r.Combination == "ELU" && r.Strip == "pilar").ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(Math.Abs(r.Station - 2) >= 0.15 - 1e-9, $"fila em {r.Station}"));
    }

    [Fact]
    public void Prestressed_service_stresses_use_the_mean_of_the_strip_and_not_the_peak_over_the_column()
    {
        // Laje lisa 4 × 4 com pilar no centro, malha de 0,25 m e quase permanente = Q: a pior tensão sai de N e M médios
        // da faixa de pilar (1,5 a 2,5) na fila de cascas que governa, σ = N/h ± 6M/h². O pico da casca junto ao pilar é
        // maior e cresce ao refinar a malha, por isso não serve de critério.
        var m = FlatSlab(p => p with
        {
            MeshSize = 0.25,
            Tendons = [new SlabTendon("C1", [new(0, 2, 0), new(4, 2, 0)], [0, 0], 1e-6, "P") { Area = 1e-4, Prestressing = PrestressLevel.Limited }],
        });
        m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("QP", [(m.LoadCases.Single(c => c.Name == "Q"), 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var set = Run(m);
        var row = SlabChecks.Prestressed(m, set).Single(r => r.Combination == "QP");
        var qp = set.States.Single(s => s.Name == "QP" && s.Kind == ResultKind.Combination).State!;
        var shells = set.Model!.Shells.Where(s => s.Id > Reacao.Core.Preprocessing.AnalysisModel.PlateShellBlock && s.Id <= 2 * Reacao.Core.Preprocessing.AnalysisModel.PlateShellBlock).ToList();
        double Coordinate(ShellElement e, bool along) => e.Nodes.Average(n => (row.Direction == 'x') == along ? n.X : n.Y);
        var station = row.Direction == 'x' ? row.X : row.Y;
        double M(ShellElement e) => row.Direction == 'x' ? qp.Shell(e.Id).Mx : qp.Shell(e.Id).My;
        double N(ShellElement e) => row.Direction == 'x' ? qp.Shell(e.Id).Nx : qp.Shell(e.Id).Ny;
        double W(ShellElement e) => e.Nodes.Max(n => row.Direction == 'x' ? n.Y : n.X) - e.Nodes.Min(n => row.Direction == 'x' ? n.Y : n.X);
        // Governa a face do pilar de 30 cm, com a reta pelas duas filas do vão mais perto dela.
        Assert.Equal(0.15, Math.Abs(station - 2), 6);
        var side = Math.Sign(station - 2);
        var near = shells.Where(e => side * (Coordinate(e, true) - station) > 0 && Coordinate(e, false) is > 1.5 and < 2.5).GroupBy(e => Math.Round(Coordinate(e, true), 6))
            .OrderBy(g => side * g.Key).Take(2).Select(g => (At: g.Key, Shells: g.ToList())).ToList();
        // Seis cascas na faixa de pilar de 1 m: as de 0,25 m e as linhas de refino a 6,25 cm do pilar (SlabBeamShearMeshTests).
        Assert.All(near, g => Assert.Equal((6, 1.0), (g.Shells.Count, Math.Round(g.Shells.Sum(W), 9))));
        double AtFace(Func<ShellElement, double> f) => near.Select(g => g.Shells.Sum(e => f(e) * W(e))).ToArray() is var v ? v[0] + (v[1] - v[0]) * (station - near[0].At) / (near[1].At - near[0].At) : 0;
        var (mean, axial) = (AtFace(M), AtFace(N));
        Assert.Equal(axial / H - 6 * mean / (H * H), row.Check.Top, 6);
        Assert.Equal(axial / H + 6 * mean / (H * H), row.Check.Bottom, 6);
        var peak = shells.Max(e => Math.Abs(row.Direction == 'x' ? qp.Shell(e.Id).Mx : qp.Shell(e.Id).My));
        Assert.True(peak > Math.Abs(mean) * 1.05);
    }

    [Fact]
    public void Long_term_losses_also_reduce_the_hyperstatic_moment_of_strips_without_tendons()
    {
        // Pela faixa central não passa cabo: todo o momento do caso P nela é hiperestático e cai com as perdas progressivas.
        // Com perdas de 40 %, Md anda 40 % do caminho entre o valor sem perdas e o da laje sem cabo.
        double Middle(double force, double losses)
        {
            var m = FlatSlab(p => p with
            {
                Tendons = [new SlabTendon("C1", [new(0, 2, 0), new(1, 2, 0), new(2, 2, 0), new(3, 2, 0), new(4, 2, 0)], [0, -0.05, 0.05, -0.05, 0], force, "P")
                    { Friction = 0, Wobble = 0, Area = 1e-4, LongTermLosses = losses }],
            });
            m.AddCombination("ELU P", (m.LoadCases.Single(c => c.Name == "Q"), 1.0), (m.AddLoadCase(new LoadCase("P")), 1.0));
            var rows = SlabChecks.PrestressedUltimate(m, Run(m)).Where(r => r.Direction == 'x' && r.Combination == "ELU P" && r.Strip == "central" && r.Top).ToList();
            Assert.Single(rows.Select(r => r.Station > 2 ? 4 - r.Station : r.Station).Distinct());
            return rows[0].Md;
        }

        var (bare, full) = (Middle(1e-6, 0), Middle(100, 0));
        Assert.True(Math.Abs(bare - full) > 0.02 * bare);
        Assert.Equal(full + 0.4 * (bare - full), Middle(100, 0.4), 6);
    }

    // Laje lisa 4 × 4 m apoiada nos cantos, com um pilar 30 × 30 de 3 m no centro.
    private static StructuralModel FlatSlab(Func<Plate, Plate>? change = null, int corners = 4)
    {
        const double L = 4;
        var (m, _) = Slab(L, L);
        if (change is not null)
            m.SetPlate(change(m.Plates.Single()));
        var id = 1;
        foreach (var (x, y) in new[] { (0.0, 0.0), (L, 0.0), (L, L), (0.0, L) }.Take(corners))
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var top = m.AddNode(10, L / 2, L / 2, 0);
        var bottom = m.AddNode(11, L / 2, L / 2, -3);
        m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
        const double c = 0.3;
        var section = new Section("30x30", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4))
        {
            Bounds = new SectionBounds(-c / 2, c / 2, -c / 2, c / 2),
        };
        m.AddMember(new Member(1, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
        return m;
    }

    [Fact]
    public void Two_way_ribbed_slab_checks_the_solid_region_around_the_column_as_a_solid_slab()
    {
        // Nervurada em duas direções sobre pilar central (laje lisa 4 × 4): a região maciça de 2 × 2 m em volta do pilar
        // sai da conta por nervura e é verificada como maciça de h = altura total (faixa de 1 m; cortante 19.4.1, VRd1,
        // fora do contorno C' da punção, a 2d da face do pilar: 0,15 + 0,52 = 0,67 m do eixo).
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.12, TotalHeight = 0.30, Topping = 0.05 };
        static IReadOnlyList<Vector3> Square(double x0, double y0, double x1, double y1) =>
            [new(x0, y0, 0), new(x1, y0, 0), new(x1, y1, 0), new(x0, y1, 0)];
        var plain = FlatSlab(p => p with { System = system });
        var withRegion = FlatSlab(p => p with { System = system, Regions = [new SlabRegion(SlabRegionKind.Solid, Square(1.0, 1.0, 3.0, 3.0)) { Thickness = 0.30 }] });

        var without = Assert.Single(SlabChecks.Ribbed(plain, Run(plain)));
        var set = Run(withRegion);
        var with = Assert.Single(SlabChecks.Ribbed(withRegion, set));

        Assert.Equal((0.0, 0.0), (without.SolidMd, without.SolidVd));
        Assert.True(with.SolidMd > 0 && with.SolidVd > 0);
        // O pico negativo por nervura junto ao pilar fica na região maciça.
        Assert.True(Math.Abs(with.MdNegative) < Math.Abs(without.MdNegative));
        var concrete = new ConcreteDesignParameters(30);
        var strip = RectangularBeamFlexure.Design(1, 0.30, with.D, 0.30 - with.D, with.SolidMd, concrete);
        Assert.True(with.ShearUtilization >= with.SolidVd / SlabShear.VRd1(1, with.D, strip.As, concrete) - 1e-9);
    }

    [Fact]
    public void Solid_region_over_an_edge_column_anchors_its_top_bars_with_a_hook()
    {
        // Nervurada em duas direções apoiada nos cantos, com pilar de borda em (2; 0) e região maciça em volta dele. As barras
        // de cima saem com gancho na borda e precisam ancorar até a face de dentro do pilar (9.4.2.5, ℓb,nec = 0,7·ℓb·As,calc/As,ef):
        // com o pilar de 30 cm há 15 cm menos o cobrimento, e a armadura cresce; com 1 m de pilar (só a medida muda, o
        // cálculo é o mesmo) fica a da flexão. O gancho leva o momento médio na faixa do pilar, menor que o pico. Antes a barra começava reta na borda e não ancorava (prédio de Paiva).
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.12, TotalHeight = 0.30, Topping = 0.05 };
        RibbedSlabRow Row(double depth)
        {
            var (m, _) = Slab(4, 4);
            m.SetPlate(m.Plates.Single() with
            {
                System = system,
                Regions = [new SlabRegion(SlabRegionKind.Solid, [new(1.4, 0, 0), new(2.6, 0, 0), new(2.6, 0.9, 0), new(1.4, 0.9, 0)]) { Thickness = 0.30 }],
            });
            var id = 1;
            foreach (var (x, y) in new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 4.0), (0.0, 4.0) })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
            var (top, bottom) = (m.AddNode(10, 2, 0, 0), m.AddNode(11, 2, 0, -3));
            m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
            const double c = 0.3;
            var section = new Section("pilar", c * c, Math.Pow(c, 4) / 12, Math.Pow(c, 4) / 12, 0.141 * Math.Pow(c, 4))
                { Bounds = new SectionBounds(-depth / 2, depth / 2, -depth / 2, depth / 2) };
            m.AddMember(new Member(1, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
            return Assert.Single(SlabChecks.Ribbed(m, Run(m)));
        }

        var (narrow, wide) = (Row(0.30), Row(1.0));
        Assert.True(wide.SolidAs > 0);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var (peak, _) = ConcreteMemberDesigner.HookedSolidTop(wide.SolidAs, 0.30, 0.15 - cover, new ConcreteDesignParameters(30));
        Assert.InRange(narrow.SolidAs, 1.2 * wide.SolidAs, peak);
    }

    [Fact]
    public void Solid_region_edge_anchors_only_its_own_moment_up_to_the_outer_face_of_the_edge_beam()
    {
        // Caso mínimo do prédio de Paiva: nervurada com um pilar interno muito solicitado e um pilar de borda de 20 cm pouco
        // solicitado, com viga de borda de 20 cm. O gancho do pilar de borda ancora o momento da região dele, e não o pico
        // sobre o pilar interno; e a barra vai até a face de fora da viga: 20 cm menos o cobrimento, e não 10. Antes o maior
        // momento da laje ia para os 10 cm, e a laje reprovava na flexão.
        var (m, _) = Slab(8, 8);
        List<SlabRegion> regions =
        [
            new(SlabRegionKind.Solid, [new(3.4, 0, 0), new(4.6, 0, 0), new(4.6, 0.9, 0), new(3.4, 0.9, 0)]) { Thickness = 0.30 },
            new(SlabRegionKind.Solid, [new(3.2, 3.2, 0), new(4.8, 3.2, 0), new(4.8, 4.8, 0), new(3.2, 4.8, 0)]) { Thickness = 0.30 },
        ];
        m.SetPlate(m.Plates.Single() with
        {
            System = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.12, TotalHeight = 0.30, Topping = 0.05 },
            Regions = regions,
        });
        var id = 1;
        foreach (var (x, y) in new[] { (0.0, 0.0), (8.0, 0.0), (8.0, 8.0), (0.0, 8.0), (4.0, 8.0), (0.0, 4.0), (8.0, 4.0) })
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var section = new Section("pilar", 0.04, 1.33e-4, 1.33e-4, 2.2e-4) { Bounds = new SectionBounds(-0.1, 0.1, -0.1, 0.1) };
        var member = 1;
        foreach (var y in new[] { 0.0, 4.0 })
        {
            var (top, bottom) = (m.AddNode(id++, 4, y, 0), m.AddNode(id++, 4, y, -3));
            m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
            m.AddMember(new Member(member++, bottom, top, section, C30) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        m.AddMember(new Member(member, m.GetNode(1), m.GetNode(2), new Section("viga", 0.1, 2.08e-3, 3.33e-4, 1e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) }, C30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var row = Assert.Single(SlabChecks.Ribbed(m, Run(m)));
        Assert.Null(row.Error);
        var concrete = new ConcreteDesignParameters(30);
        var flexure = RectangularBeamFlexure.Design(1, 0.30, row.D, 0.30 - row.D, row.SolidMd, concrete).As;
        Assert.True(row.FlexureOk);
        Assert.Equal(flexure, row.SolidAs, 9); // governa o pilar interno, sem o aumento do gancho
        // Só com 10 cm o pico do pilar interno não ancoraria em bitola nenhuma: era a reprovação.
        Assert.True(ConcreteMemberDesigner.HookedSolidTop(flexure, 0.30, 0.10 - 0.025, concrete) is { Fits: false });
    }

    [Fact]
    public void Column_under_a_flat_slab_gets_punching_with_its_axial_force()
    {
        const double L = 4;
        var m = FlatSlab();
        var set = Run(m);
        var row = Assert.Single(SlabChecks.PunchingChecks(m, set));
        Assert.Equal(1, row.Column);
        Assert.Equal(PunchingPosition.Interior, row.Position);
        Assert.Equal(PunchingCase.Plain, row.Case);
        var n = new ResultDesignForces(set).ForcesAt(1, "ELU", 3)!;
        Assert.Equal(Math.Abs(n.N), row.Fsd, 6);
        Assert.InRange(row.Fsd, 0.2 * Q * L * L, Q * L * L); // o pilar central leva parte dos 160 kN
        Assert.True(row.Result.TauSdC > 0 && row.Result.TauRd1 > 0);
        Assert.Equal(Math.Max(row.Result.TauSdC / row.Result.TauRd2, row.Result.TauSdC1 / row.Result.TauRd1), row.Utilization, 9);
    }

    [Fact]
    public void Punching_studs_enter_the_steel_takeoff_of_the_slab()
    {
        // Estabilidade dependente da laje: 19.5.3.5 da NBR 6118:2023 pede armadura mesmo com τSd ≤ τRd1.
        var m = FlatSlab();
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.PunchingGlobal] = "true" } });
        var set = Run(m);
        var row = Assert.Single(SlabChecks.PunchingChecks(m, set));
        var steel = row.Result.Steel!;
        var studs = row.Studs!;
        Assert.Equal(("CP1", 0.010, steel.Lines * steel.Contours), (studs.Mark, studs.Diameter, studs.Quantity));
        var cover = ConcreteCriteria.ForSlabs(m).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        Assert.Equal(H - 2 * cover, studs.Length, 9);

        var forces = new ResultDesignForces(set);
        var flexure = SlabChecks.Flexure(m, set).ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY));
        var bare = ConcreteMemberDesigner.Quantities(m, forces, TestContext.Current.CancellationToken, slabSteel: flexure);
        var full = ConcreteMemberDesigner.Quantities(m, forces, TestContext.Current.CancellationToken, slabSteel: flexure, slabStuds: SlabChecks.Studs([row]));
        // À mão: φ 10 tem π·0,010²/4·7850 = 0,6165 kg/m.
        Assert.Equal(steel.Lines * steel.Contours * (H - 2 * cover) * 0.6165, full.SteelMass - bare.SteelMass, 2);
        Assert.Contains("CP1", Assert.Single(full.Slabs).Steel.Select(b => b.Mark));

        // Sem a malha, a laje só com conectores soma no total e segue na lista das peças sem barras.
        var only = ConcreteMemberDesigner.Quantities(m, forces, TestContext.Current.CancellationToken, slabStuds: SlabChecks.Studs([row]));
        Assert.Contains(only.Undetailed, u => u.Kind == "Lajes");
        Assert.Equal(studs.Mass, Assert.Single(only.Slabs).SteelMass, 9);

        var list = Assert.Single(Reports.ProjectMemorial.Build(m, set, ApostilaLevel.Technical).Chapters.SelectMany(c => c.Tables),
            t => t.Title.StartsWith("Lista de ferros dos conectores", StringComparison.Ordinal));
        Assert.Equal(["1", "1", "CP1", "10", studs.Quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)], Assert.Single(list.Rows).Take(5));
    }

    // A mesma laje lisa em quadrados de 2 × 2 m que se encontram no pilar: contorno crítico de pilar interno, uma linha só,
    // e quase a mesma força da laje inteira (a malha muda um pouco). Sem um dos quadrados sobra 270° de laje: borda.
    [Theory]
    [InlineData(4, PunchingPosition.Interior)]
    [InlineData(3, PunchingPosition.Edge)]
    [InlineData(2, PunchingPosition.Edge)]
    [InlineData(1, PunchingPosition.Corner)]
    public void Plates_that_meet_at_the_column_are_one_slab(int plates, PunchingPosition expected)
    {
        var whole = FlatSlab();
        var m = FlatSlab(p => p with { Outline = [new(0, 0, 0), new(2, 0, 0), new(2, 2, 0), new(0, 2, 0)] }, corners: plates);
        foreach (var (id, x, y) in new[] { (2, 2.0, 0.0), (3, 2.0, 2.0), (4, 0.0, 2.0) }.Take(plates - 1))
        {
            m.SetPlate(m.Plates.First() with { Id = id, Name = $"L{id}", Outline = [new(x, y, 0), new(x + 2, y, 0), new(x + 2, y + 2, 0), new(x, y + 2, 0)] });
            m.LoadCases[0].Add(new PlatePressure(id, -Q));
        }

        var row = Assert.Single(SlabChecks.PunchingChecks(m, Run(m)));
        Assert.Equal(expected, row.Position);
        if (plates == 4)
        {
            var one = Assert.Single(SlabChecks.PunchingChecks(whole, Run(whole)));
            Assert.InRange(row.Fsd / one.Fsd, 0.95, 1.05);
            Assert.InRange(row.Utilization / one.Utilization, 0.9, 1.1);
        }
    }

    [Fact]
    public void Draped_tendon_over_the_column_relieves_the_punching_force()
    {
        // Cabo em x pelo pilar (y = 2), ±5 cm a cada metro: inclinação 0,1/1 nos trechos que cruzam C' (2d da face, d ≈ 0,12).
        // Sem atrito, 1000·(1 − 0,10)·(1 − 0,15) = 765 kN (perda 23,5 % < 35 %: Pk,inf = Pm, 9.6.1.3); duas travessias:
        // 2·765·sen(atan 0,1) = 152,2 kN tirados de FSd (NBR 6118:2023, 19.5.5).
        var m = FlatSlab(p => p with
        {
            Tendons = [new SlabTendon("C1", [new(0, 2, 0), new(1, 2, 0), new(2, 2, 0), new(3, 2, 0), new(4, 2, 0)], [0, -0.05, 0.05, -0.05, 0], 1000, "P")
                { ElasticShortening = 0.10, LongTermLosses = 0.15 }],
        });
        m.AddLoadCase(new LoadCase("P"));
        var row = Assert.Single(SlabChecks.PunchingChecks(m, Run(m)));
        Assert.Equal(2 * 765 * Math.Sin(Math.Atan(0.1)), row.TendonLift, 6);
        var plain = Assert.Single(SlabChecks.PunchingChecks(FlatSlab(), Run(FlatSlab())));
        Assert.True(row.Utilization < plain.Utilization);
    }

    [Fact]
    public void Drop_panel_and_nearby_opening_change_the_punching_check()
    {
        static Vector3[] Square(double x0, double y0, double x1, double y1, double z = 0) =>
            [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)];

        // Ábaco de 1,2 × 1,2 m e 24 cm: ℓc = 0,45 m em volta do pilar 30 × 30 (19.5.2.5).
        var withDrop = FlatSlab(p => p with { Regions = [new SlabRegion(SlabRegionKind.Drop, Square(1.4, 1.4, 2.6, 2.6)) { Thickness = 0.24 }] });
        var drop = Assert.Single(SlabChecks.PunchingChecks(withDrop, Run(withDrop)));
        Assert.Equal(PunchingCase.Capital, drop.Case);

        // Abertura de 30 × 30 cm a 25 cm da face do pilar: tira um trecho do contorno C' (19.5.2.6).
        var withHole = FlatSlab(p => p with { Openings = [Square(2.4, 1.85, 2.7, 2.15)] });
        var hole = Assert.Single(SlabChecks.PunchingChecks(withHole, Run(withHole)));
        Assert.Equal(PunchingCase.Openings, hole.Case);
        var plain = Assert.Single(SlabChecks.PunchingChecks(FlatSlab(), Run(FlatSlab())));
        Assert.True(hole.Result.TauSdC1 / hole.Fsd > plain.Result.TauSdC1 / plain.Fsd); // mesmo esforço, perímetro menor

        // Encostada na face do pilar: antes ficava de fora da conta, sem aviso.
        var touching = FlatSlab(p => p with { Openings = [Square(2.15, 1.85, 2.45, 2.15)] });
        var beside = Assert.Single(SlabChecks.PunchingChecks(touching, Run(touching)));
        Assert.Equal(PunchingCase.Openings, beside.Case);
        Assert.True(beside.Result.TauSdC1 / beside.Fsd > hole.Result.TauSdC1 / hole.Fsd && beside.Result.TauSdC / beside.Fsd > 1.2 * plain.Result.TauSdC / plain.Fsd);
    }

    [Fact]
    public void Fire_uses_the_flat_and_the_ribbed_tables_and_never_passes_a_prestressed_slab()
    {
        // NBR 15200:2024, 8.2, TRRF de 60 min: lisa h 180; nervura de 10 cm em uma direção, c1 45 e capa 80.
        static SlabFireRow Row(StructuralModel m)
        {
            m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "60" } });
            var set = Run(m);
            return Assert.Single(SlabChecks.Fire(m, SlabChecks.Flexure(m, set), SlabChecks.Ribbed(m, set)));
        }

        var flat = Row(FlatSlab());
        Assert.Equal(("lisa, sobre pilares", H, 0.180, false), (flat.Kind, flat.Height, flat.HeightNeeded, flat.Ok));
        var ribbed = Row(RibbedOneWay());
        Assert.Equal(("nervurada em uma direção", 0.05, 0.080, false), (ribbed.Kind, ribbed.Height, ribbed.HeightNeeded, ribbed.Ok));
        Assert.Equal((0.10, 0.045), (ribbed.RibWidthNeeded!.Value, ribbed.C1Needed));
        var hollow = RibbedOneWay();
        hollow.SetPlate(hollow.Plates.Single() with { System = new SlabSystem(SlabType.HollowCore) { Direction = new Vector3(1, 0, 0), Product = "PA 15" } });
        hollow.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "60" } });
        var row = Assert.Single(SlabChecks.Fire(hollow, [], []));
        Assert.True(!row.Ok && row.Error!.Contains("alveolar"));
    }

    [Fact]
    public void Fire_checks_the_tendons_with_15_mm_more()
    {
        // NBR 15200:2024, 8.2.1 e Tabela 6 (uma direção): 60 min pede 20 + 15 = 35 mm. Laje de 16 cm, cabo 4 cm abaixo do meio: c1 = 80 − 40 = 40 mm.
        SlabFireRow Row(double eccentricity)
        {
            var (m, _) = Slab(4, 2);
            m.SetPlate(m.Plates.Single() with { Tendons = [new SlabTendon("C1", [new(0, 1, 0), new(2, 1, 0), new(4, 1, 0)], [0, eccentricity, 0], 100, "P")] });
            m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "60" } });
            return Assert.Single(SlabChecks.Fire(m, [], []));
        }

        var row = Row(-0.04);
        Assert.Null(row.Error);
        Assert.Equal((0.040, 0.035, true), (Math.Round(row.C1, 9), Math.Round(row.C1Needed, 9), row.Ok));
        Assert.False(Row(-0.05).Ok);
    }

    // Nervuras de 10 cm a cada 50 cm, h = 30 cm, mesa de 5 cm, 6 m biapoiadas.
    internal static StructuralModel RibbedOneWay()
    {
        const double L = 6, B = 2;
        var (m, _) = Slab(L, B);
        var system = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        m.SetPlate(m.Plates.Single() with { System = system });
        var id = 1;
        foreach (var y in new[] { 0.25, 0.75, 1.25, 1.75 })
        {
            foreach (var x in new[] { 0.0, L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        var post = m.AddNode(100, 0, 0.25, -1); // o cálculo recusa modelo sem barras (ver o teste da laje em uma direção)
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));
        return m;
    }

    [Fact]
    public void One_way_ribbed_slab_gets_each_rib_as_a_tee_beam()
    {
        // Nervuras de 10 cm a cada 50 cm, h = 30 cm, mesa de 5 cm, 6 m biapoiadas: M ≈ q·s·L²/8 = 10·0,5·36/8 = 22,5 kN·m
        // por nervura (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3), com a parte que a capa em casca leva somada.
        const double L = 6;
        var m = RibbedOneWay();
        var system = m.Plates.Single().System!;
        var set = Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var row = Assert.Single(SlabChecks.Ribbed(m, set));
        Assert.Null(row.Error);
        Assert.Equal(4, row.Ribs);
        Assert.InRange(row.MdPositive, 0.97 * 22.5, 1.03 * 22.5);
        var concrete = new ConcreteDesignParameters(30);
        Assert.Equal(SlabTypeDesign.RibFlexure(system, row.D, row.MdPositive, concrete).As, row.AsPositive, 12);
        // Cortante da barra da nervura mais a da capa em casca: q·s·L/2 = 15 kN; a nervura da borda, ligada ao
        // montante deste modelo, leva um pouco mais que a sua faixa.
        Assert.InRange(row.Vd, 0.97 * 10 * 0.5 * L / 2, 1.10 * 10 * 0.5 * L / 2);
        Assert.Equal(SlabTypeDesign.RibShear(system, row.D, row.Vd, row.AsPositive, concrete).Utilization, row.ShearUtilization, 12);
        Assert.True(row.GeometryOk);
        Assert.Empty(SlabChecks.Flexure(m, set)); // a nervurada não entra na aba das maciças
        // Flecha e fissuras da nervurada não são verificadas: nunca sai "atende" limpo.
        Assert.Equal(["NERVURADA_SEM_ELS"], row.Pending.Select(x => x.Code));
    }

    // A mesma nervurada, VSd = 15 kN: 18.3.2.4 pede 1,5·15/43,48 = 0,52 cm² ancorados por nervura, de 2 φ12,5 (ℓb de uns 42 cm em C30).
    // Com gancho, a viga de 8 cm ancora 5,5/0,7 cm dos 42 (0,46 cm²); a de 14 cm, o dobro, mas os 11,5 cm retos não chegam ao
    // mínimo de 9.4.2.5, o maior entre 0,3·42 = 12,6, 10φ = 12,5 e 10 cm. A de 16 cm passa.
    [Theory]
    [InlineData(0.08, "cm² ancorados")]
    [InlineData(0.14, "11,5 cm retos")]
    [InlineData(0.16, null)]
    public void Ribs_that_do_not_anchor_in_the_edge_beam_are_pending(double width, string? pending)
    {
        var m = RibbedOneWay();
        var set = Run(m);
        m.AddMember(new Member(200, m.AddNode(200, 0, 0, 0), m.AddNode(201, 0, 2, 0), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(width, 0.40)), C30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var row = Assert.Single(SlabChecks.Ribbed(m, set));
        var text = row.Pending.SingleOrDefault(x => x.Code == "NERVURA_ANCORAGEM").Message;
        if (pending is null)
            Assert.Null(text);
        else
            Assert.Contains(pending, text);
    }

    // Nervuras em y = 0,25, 0,75, 1,25 e 1,75. A abertura de y = 0,5 a 1,5 corta duas, de cada lado; uma viga a 10 cm de uma borda
    // segura as duas pontas desse lado, e a abertura entre nervuras (y de 0,8 a 1,2) não corta nenhuma.
    [Theory]
    [InlineData(0.5, 1.5, false, 4)]
    [InlineData(0.5, 1.5, true, 2)]
    [InlineData(0.8, 1.2, false, 0)]
    public void Ribs_cut_by_an_opening_without_an_edge_beam_are_pending(double y0, double y1, bool beam, int cut)
    {
        var m = RibbedOneWay();
        m.SetPlate(m.Plates.Single() with { Openings = [[new(2, y0, 0), new(3, y0, 0), new(3, y1, 0), new(2, y1, 0)]] });
        if (beam)
            m.AddMember(new Member(200, m.AddNode(200, 1.9, 0, 0), m.AddNode(201, 1.9, 2, 0), m.Members.First().Section, C30));
        Assert.Equal(cut, SlabChecks.CutRibs(m, m.Plates.Single()));
        if (!beam)
            Assert.Equal(cut > 0, Assert.Single(SlabChecks.Ribbed(m, Run(m))).Pending.Any(x => x.Code == "NERVURA_ABERTURA"));
        // Nas duas direções (x = 0,25, 0,75, …) a abertura de x = 2 a 3 corta mais duas nervuras, de cada lado; a região maciça em volta segura todas.
        var plate = m.Plates.Single();
        m.SetPlate(plate with { System = plate.System! with { TwoWay = true } });
        Assert.Equal(cut + 4, SlabChecks.CutRibs(m, m.Plates.Single()));
        m.SetPlate(m.Plates.Single() with { Regions = [new(SlabRegionKind.Solid, [new(1.7, 0, 0), new(3.3, 0, 0), new(3.3, 2, 0), new(1.7, 2, 0)]) { Thickness = 0.25 }] });
        Assert.Equal(0, SlabChecks.CutRibs(m, m.Plates.Single()));
    }

    [Fact]
    public void One_way_ribbed_slab_deflection_and_cracks_use_the_tee_rib()
    {
        // A nervurada do teste acima com quase permanente 0,4·q e frequente 0,6·q. A flecha elástica da nervura biapoiada é
        // 5·(0,4·q·s)·L⁴/(384·E·I) com I da seção T bruta (mesa 50 × 5, alma 10 × 25), Martha, Análise de Estruturas, 2. ed.,
        // 2017, cap. 3. Ma ≈ 0,4·22,5 = 9 kN·m. A correção é a de Branson da viga T (17.3.2.1.1, BeamDeflection.TeeStiffness,
        // já conferida) com a As positiva da nervura, vezes 1 + φ; limite ℓ/250 e wk ≤ 0,3 mm (CAA II).
        const double L = 6;
        var m = RibbedOneWay();
        var q = m.LoadCases.Single();
        m.AddCombination(new LoadCombination("QP", [(q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        var set0 = Run(m);
        var row = Assert.Single(SlabChecks.Ribbed(m, set0));
        var sv = Assert.IsType<SlabServiceRow>(row.Service);
        Assert.Null(sv.Error);
        var (bf, hf, bw, h) = (0.5, 0.05, 0.10, 0.30);
        var ycg = (bf * hf * hf / 2 + bw * (h - hf) * (hf + (h - hf) / 2)) / (bf * hf + bw * (h - hf));
        var ic = bf * hf * hf * hf / 12 + bf * hf * Math.Pow(ycg - hf / 2, 2) + bw * Math.Pow(h - hf, 3) / 12 + bw * (h - hf) * Math.Pow(hf + (h - hf) / 2 - ycg, 2);
        var beam = 5 * 0.4 * Q * 0.5 * Math.Pow(L, 4) / (384 * E * ic);
        Assert.Equal(beam, sv.ElasticDeflection, 0.10 * beam);
        Assert.InRange(sv.MaQuasiPermanent, 0.95 * 9, 1.05 * 9);
        // Trecho a trecho na parábola 4·M·t·(1 − t): ∫ M²/r / ∫ M², com r = (EI)eq/(E·Ic) do momento de cada seção. Pelo
        // critério, a seção do meio na nervura inteira.
        double Ratio(double ma) => BeamDeflection.TeeStiffness(bf, hf, bw, h, row.D, row.AsPositive, ma, new ConcreteDesignParameters(30), E, true) is var t ? t.EI / (E * t.Ic) : 0;
        var strip = Enumerable.Range(0, 1000).Select(i => (i + 0.5) / 1000).Select(t => 4 * sv.MaQuasiPermanent * t * (1 - t)).ToList();
        var factor = strip.Sum(x => x * x / Ratio(x)) / strip.Sum(x => x * x);
        Assert.True(factor > 1.2);
        Assert.Equal(factor, sv.StiffnessFactor, 0.05 * factor);
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SlabCriticalSection] = "true" } });
        Assert.Equal(1 / Ratio(sv.MaQuasiPermanent), Assert.Single(SlabChecks.Ribbed(m, set0)).Service!.StiffnessFactor, 0.02 * factor);
        Assert.Equal(sv.ElasticDeflection * sv.StiffnessFactor * (1 + sv.CreepFactor), sv.Deflection, 12);
        Assert.Equal((L / 250, 0.0003), (sv.DeflectionLimit, sv.WkLimit));
        Assert.InRange(sv.MaFrequent, 0.95 * 13.5, 1.05 * 13.5);
        Assert.True(sv.Wk > 0);
        Assert.DoesNotContain(row.Pending, x => x.Code == "NERVURADA_SEM_ELS");
        Assert.Equal(sv.Ok, row.Ok);
    }

    [Fact]
    public void Ribbed_slab_on_beams_takes_the_beam_descent_with_the_beam_own_correction()
    {
        // A nervurada de 6 m do teste acima apoiada em duas vigas de concreto 20 × 50 de 4 m (y = 0 a 4, apoios nas pontas).
        // A flecha elástica no meio da nervura soma a descida da viga (a maior flecha nos nós dela) e a flexão da nervura
        // entre as vigas. 17.3.2.1: cada peça com a sua correção. A nervura fissura (Branson da T); a viga, com Ma bem abaixo
        // de Mr (Ma ≈ 0,4·10·3·4²/8 = 24 contra 1,5·fctm·I/(h/2) ≈ 36 kN·m), fica com a rigidez bruta (17.3.2.1.1) e só a fluência (17.3.2.1.2). Antes, a descida da viga levava o fator
        // da nervura (cerca de 3), que não é o dela.
        const double L = 6, B = 4;
        var (m, q) = Slab(L, B);
        var system = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        m.SetPlate(m.Plates.Single() with { System = system });
        var beam = new Section("V 20x50", 0.10, 0.2 * 0.125 / 12, 0.5 * 0.008 / 12, 1.03e-3) { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) };
        var id = 1;
        foreach (var x in new[] { 0.0, L })
        {
            var (a, b) = (m.AddNode(id++, x, 0, 0), m.AddNode(id++, x, B, 0));
            m.AddSupport(new Support(a, [true, true, true, false, false, false]));
            m.AddSupport(new Support(b, [x == 0, true, true, false, false, false]));
            m.AddMember(new Member(id++, a, b, beam, C30));
        }

        m.AddCombination(new LoadCombination("QP", [(q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.AddCombination(new LoadCombination("FREQ", [(q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        var set = Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var sv = Assert.IsType<SlabServiceRow>(Assert.Single(SlabChecks.Ribbed(m, set)).Service);
        Assert.Null(sv.Error);
        var qp = set.States.Single(s => s.Name == "QP" && s.Kind == ResultKind.Combination).State!;
        var edge = set.Model!.Nodes.Where(n => Math.Abs(n.Z) < 1e-6 && (n.X < 1e-6 || n.X > L - 1e-6)).Max(n => Math.Abs(qp.Displacement(n.Id).Uz));
        Assert.InRange(edge, 0.05 * sv.ElasticDeflection, 0.95 * sv.ElasticDeflection);
        Assert.True(sv.StiffnessFactor > 1.2);
        var expected = (sv.ElasticDeflection - edge) * sv.StiffnessFactor * (1 + sv.CreepFactor) + edge * (1 + sv.CreepFactor);
        Assert.Equal(expected, sv.Deflection, 0.02 * expected);
    }

    [Fact]
    public void Lattice_slab_calculated_with_fixed_joists_is_pending()
    {
        // Treliçada calculada com a nervura engastada nas vigas: a positiva sai menor que a da vigota biapoiada e o negativo
        // não existe na vigota (frente de comparação com outro programa: 0,49 contra 1,02 a 1,26 cm²). Pendência, não "atende".
        var m = RibbedOneWay();
        var plate = m.Plates.Single();
        m.SetPlate(plate with { System = plate.System! with { Type = SlabType.Lattice, Product = "TR 8644" } });
        var row = Assert.Single(SlabChecks.Ribbed(m, Run(m)));
        Assert.Contains(row.Pending, x => x.Code == "VIGOTA_ENGASTADA");

        // Vigota biapoiada (formato 54, rótula na ponta da nervura): sem a pendência; o enchimento não escolhido, a flecha e a fissura seguem pendentes.
        var pinned = m.Plates.Single();
        m.SetPlate(pinned with { System = pinned.System! with { PinnedRibs = true } });
        Assert.Equal(["ENCHIMENTO_SEM_PESO", "NERVURADA_SEM_ELS"], Assert.Single(SlabChecks.Ribbed(m, Run(m))).Pending.Select(x => x.Code));
    }

    /// <summary>
    /// Nervurada em duas direções com um canto cortado (malha com triângulos): o triângulo prende a torção reduzida da casca
    /// equivalente (ShellFeatureTests, Fator_de_torcao_...), o momento positivo da nervura sairia baixo, então o cálculo avisa e
    /// a laje sai sem verificação em vez de "atende". A mesma laje retangular (só quadriláteros) é verificada.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ribbed_two_way_slab_meshed_with_triangles_is_not_verified(bool triangles)
    {
        var m = new StructuralModel();
        Vector3[] outline = triangles
            ? [new(0, 0, 0), new(4, 0, 0), new(4, 3, 0), new(3, 4, 0), new(0, 4, 0)]
            : [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)];
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        m.SetPlate(new Plate(1, outline, 0.30, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0), System = system });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        var id = 1;
        foreach (var c in outline)
            m.AddSupport(new Support(m.AddNode(id++, c.X, c.Y, 0), [true, true, true, false, false, false]));
        var post = m.AddNode(100, 0, 0, -1); // o cálculo recusa modelo sem barras
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var set = Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var row = Assert.Single(SlabChecks.Ribbed(m, set));
        Assert.Equal(triangles, set.Messages.Any(x => x.Code == "NERVURADA_EM_TRIANGULOS"));
        if (triangles)
            Assert.Equal(SlabChecks.TwistLockedText, row.Error);
        else
            Assert.Null(row.Error);
    }

    /// <summary>
    /// Nervurada em duas direções de 6 × 9 m sobre vigas altas nos quatro lados: cada direção é armada com o momento dela, e a
    /// de menos aço fica por cima, com a altura útil uma bitola menor. Antes a curta armava as duas.
    /// </summary>
    [Theory]
    [InlineData(6, 9)]
    [InlineData(9, 6)]
    public void Ribbed_two_way_slab_gets_each_direction_with_its_own_moment(double a, double b)
    {
        var m = new StructuralModel();
        Vector3[] outline = [new(0, 0, 0), new(a, 0, 0), new(a, b, 0), new(0, b, 0)];
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.6, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        m.SetPlate(new Plate(1, outline, 0.30, C30, 0.5) { Name = "L1", LocalAxisX = new Vector3(1, 0, 0), System = system });
        for (var i = 0; i < 4; i++)
            m.AddSupport(new Support(m.AddNode(i + 1, outline[i].X, outline[i].Y, 0), [true, true, true, false, false, true]));
        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), new Section("viga", 1, 1, 1, 1e-6), C30));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));

        var row = Assert.Single(SlabChecks.Ribbed(m, Run(m)));
        Assert.Null(row.Error);
        var (x, y) = row.Ways!.Value;
        var (shorter, longer) = a < b ? (x, y) : (y, x);
        // Placa apoiada com pouca torção, lados 1:1,5: 0,122 e 0,047·q·a² pela série de Navier da placa ortotrópica sem Poisson (f = 0,1).
        Assert.InRange(shorter.MdPositive, 0.9 * 0.122 * 1.4 * Q * 36 * 0.6, 1.1 * 0.122 * 1.4 * Q * 36 * 0.6);
        Assert.InRange(longer.MdPositive, 0.9 * 0.047 * 1.4 * Q * 36 * 0.6, 1.1 * 0.047 * 1.4 * Q * 36 * 0.6);
        Assert.Equal((row.MdPositive, row.AsPositive), (shorter.MdPositive, shorter.AsPositive));
        Assert.Equal(row.D, shorter.D, 9);
        Assert.Equal(row.D - 0.010, longer.D, 9);
        var concrete = new ConcreteDesignParameters(30);
        Assert.Equal(SlabTypeDesign.RibFlexure(system, longer.D, longer.MdPositive, concrete).As, longer.AsPositive, 12);
        Assert.True(longer.AsPositive < 0.7 * shorter.AsPositive);
        var steel = SlabChecks.RibbedSteel(m, Run(m))[1];
        Assert.Equal((x.AsPositive, y.AsPositive), (steel.AsPerRib, steel.Cross!.Value.Bottom));
        // Comprimento dos negativos: o diagrama da casca, já com o que a malha da mesa leva (0,9 cm²/m ou mais, no meio da capa).
        var mesh = ConcreteMemberDesigner.FlangeMeshMoment(m, m.Plates.Single());
        Assert.InRange(mesh, 0.9e-4 * 434_783 * 0.9 * (0.30 - 0.025 - 0.0063), 1.3 * 0.9e-4 * 434_783 * 0.9 * 0.275);
        var moments = SlabChecks.Moments(m, Run(m));
        Assert.InRange(moments.Max(p => a < b ? p.Mx : p.My) - mesh, 0.9 * shorter.MdPositive / 0.6, 1.02 * shorter.MdPositive / 0.6);
    }

    /// <summary>
    /// Nervuras a 45° num painel quadrado apoiado nos quatro lados: a casca equivalente flete nos eixos delas, e não nos da malha. As
    /// diagonais curtas junto aos cantos enrijecem o painel: no cálculo com o material ortotrópico girado a flecha é 0,55 da de 0°
    /// (ShellFeatureTests, Nervuras_giradas). Antes saía a mesma flecha em qualquer direção.
    /// </summary>
    [Fact]
    public void Ribs_rotated_from_the_mesh_bend_along_themselves()
    {
        double Deflection(double degrees)
        {
            var m = new StructuralModel();
            Vector3[] outline = [new(0, 0, 0), new(8, 0, 0), new(8, 8, 0), new(0, 8, 0)];
            var (c, s) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
            var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.8, RibWidth = 0.12, TotalHeight = 0.30, Topping = 0.05, Direction = new Vector3(c, s, 0) };
            m.SetPlate(new Plate(1, outline, 0.30, C30, 0.5) { Name = "L1", System = system });
            for (var i = 0; i < 4; i++)
                m.AddSupport(new Support(m.AddNode(i + 1, outline[i].X, outline[i].Y, 0), [true, true, true, false, false, true]));
            for (var i = 0; i < 4; i++)
                m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode((i + 1) % 4 + 1), new Section("viga", 1, 1, 1, 1e-6), C30));
            var q = new LoadCase("Q");
            q.Add(new PlatePressure(1, -Q));
            m.AddLoadCase(q);
            m.AddCombination("ELU", (q, 1.4));
            var set = Run(m);
            var state = set.States.Single(x => x.Name == "ELU").State!;
            return set.Plumb!.Nodes.Max(n => -state.Displacement(n.Id).Uz);
        }

        Assert.InRange(Deflection(45) / Deflection(0), 0.48, 0.62);
    }

    /// <summary>
    /// Treliçada em dois vãos de 6 m (duas lajes), nervuras de 0,5 m com apoio a cada nervura nas três linhas. Engastada na
    /// viga (padrão), a nervura é contínua: M⁻ = q·s·L²/8 = 22,5 kN·m no apoio do meio e M⁺ = 9/128·q·s·L² = 12,7 kN·m.
    /// Com a vigota biapoiada (PinnedRibs, ADR 00200), cada vão é biapoiado: M⁺ = q·s·L²/8 = 22,5 kN·m (média) e nada de M⁻
    /// (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3 e 7).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lattice_slab_with_pinned_ribs_is_simply_supported(bool pinned)
    {
        const double L = 6, B = 2;
        var m = new StructuralModel();
        var q = new LoadCase("Q");
        foreach (var k in new[] { 0, 1 })
        {
            var outline = new[] { new Vector3(k * L, 0, 0), new Vector3((k + 1) * L, 0, 0), new Vector3((k + 1) * L, B, 0), new Vector3(k * L, B, 0) };
            var system = new SlabSystem(SlabType.Lattice)
            {
                Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05, Product = "TR 8644", PinnedRibs = pinned,
            };
            m.SetPlate(new Plate(k + 1, outline, H, C30, 0.5) { Name = $"L{k + 1}", LocalAxisX = new Vector3(1, 0, 0), System = system });
            q.Add(new PlatePressure(k + 1, -Q));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        var id = 1;
        foreach (var y in new[] { 0.25, 0.75, 1.25, 1.75 })
        {
            foreach (var x in new[] { 0.0, L, 2 * L })
                m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [x == 0, true, true, false, false, false]));
        }

        var post = m.AddNode(100, 0, 0.25, -1); // o cálculo recusa modelo sem barras
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(100, post, m.GetNode(1), new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), C30));

        var set = Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var rows = SlabChecks.Ribbed(m, set);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Null(r.Error));
        var (mPos, mNeg) = (rows.Max(r => r.MdPositive), rows.Min(r => r.MdNegative));
        if (pinned)
        {
            // A capa quase sem flexão divide a carga entre as nervuras só pela malha: com a malha refinada junto ao apoio,
            // a nervura da borda leva até uns 15 % a mais e a do meio a menos (a soma fecha). A linha da laje fica com a maior.
            Assert.InRange(mPos, 0.97 * 22.5, 1.2 * 22.5);
            Assert.InRange(-mNeg, 0, 0.03 * 22.5);
        }
        else
        {
            Assert.InRange(mPos, 0.9 * 12.66, 1.1 * 12.66);
            Assert.InRange(-mNeg, 0.85 * 22.5, 1.05 * 22.5);

            // O momento anula a L/4 = 1,5 m do apoio do meio; dali a barra segue 1,5·d e a ancoragem mínima (18.3.2.3.1 e 9.4.2.5). Pela
            // regra prática (0,25 do menor lado, de 2 m) ela parava a 0,5 m.
            var moments = SlabChecks.Moments(m, set);
            Assert.InRange(moments.Min(x => x.Mx), 1.05 * -45, 0.85 * -45); // por metro, nervura a cada 0,5 m
            var ribbed = SlabChecks.RibbedSteel(m, set);
            var top = m.Plates.SelectMany(p => ConcreteMemberDesigner.PlateRebars(m, p.Id, ConcreteMemberDesigner.WithJoists(m, null, ribbed), moments, ribbed)!.Bars)
                .Where(b => b.Mark.StartsWith("N3", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(top);
            Assert.All(top, b => Assert.InRange(b.Points.Max(p => p.X) - L, 1.9, 2.4));
            Assert.All(top, b => Assert.InRange(L - b.Points.Min(p => p.X), 1.9, 2.4));
        }
    }

    // Laje sobre viga com trecho rígido transversal (pilar 7,5 cm fora do eixo da viga): a borda da laje fica sob o eixo
    // físico da viga (nó + trecho rígido) e precisa ligar-se a ela como na viga sem trecho. Antes a borda ficava solta:
    // flecha de 54 mm para 7 m e os pilares desse lado com 7 de 28 kN, sem aviso. Equilíbrio: metade da carga em cada
    // viga (laje armada numa direção apoiada em dois lados, Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
    // Com os dois pilares recuados para dentro da laje (viga paralela à linha dos nós), a malha tem nós na linha dos nós e
    // na borda no mesmo ponto da barra: antes dava "barra de comprimento nulo" e o cálculo parava.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Slab_edge_connects_to_a_beam_with_a_transverse_rigid_offset(bool lattice, bool parallel)
    {
        (double Uz, double Side) Solve(double e)
        {
            var model = Model(e);
            var set = Run(model);
            Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
            var s = set.States.First(x => x.Name == "ELU").State!;
            return (set.Model!.Nodes.Max(n => Math.Abs(s.Displacement(n.Id).Uz)), s.Reaction(13).Fz + s.Reaction(14).Fz);
        }

        StructuralModel Model(double e)
        {
            var m = new StructuralModel();
            Node[] top = [m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 0, parallel ? 2 - e : 2 + e, 3), m.AddNode(4, 4, parallel ? 2 - e : 2, 3)];
            var column = new Section("P 30x30", 0.09, 6.75e-4, 6.75e-4, 1.14e-3);
            var beam = new Section("V 15x40", 0.06, 8e-4, 1.125e-4, 3.6e-4);
            var id = 1;
            foreach (var t in top)
            {
                var b = m.AddNode(t.Id + 10, t.X, t.Y, 0);
                m.AddSupport(Support.Fixed(b));
                m.AddMember(new Member(id++, b, t, column, C30));
            }

            m.AddMember(new Member(id++, top[0], top[1], beam, C30));
            m.AddMember(new Member(id++, top[2], top[3], beam, C30) { OffsetAtStart = new Vector3(0, parallel ? e : -e, 0), OffsetAtEnd = new Vector3(0, parallel ? e : 0, 0) });
            var dir = new Vector3(0, 1, 0);
            m.SetPlate(new Plate(1, [new(0, 0, 3), new(4, 0, 3), new(4, 2, 3), new(0, 2, 3)], 0.14, C30, 0.4)
            {
                Name = "L1", LocalAxisX = dir,
                System = lattice
                    ? new SlabSystem(SlabType.Lattice) { Direction = dir, RibSpacing = 0.5, RibWidth = 0.09, TotalHeight = 0.14, Topping = 0.05, Product = "TR 08644", PinnedRibs = true }
                    : null,
            });
            var g = new LoadCase("G");
            g.Add(new PlatePressure(1, -5));
            m.AddLoadCase(g);
            m.AddCombination("ELU", (g, 1.0));
            return m;
        }

        var (uz0, side0) = Solve(0);
        var (uz, side) = Solve(0.075);
        Assert.InRange(side0, 0.45 * 40, 0.55 * 40);
        Assert.InRange(side, 0.9 * side0, 1.1 * side0);
        Assert.InRange(uz, 0, 1.5 * uz0);
        Assert.Contains(Reacao.Editor.Session.SafetyFixes.All, f => f.Pr == 1455 && f.Applies(Model(0.075))); // aviso ao abrir
        Assert.DoesNotContain(Reacao.Editor.Session.SafetyFixes.All, f => f.Pr == 1455 && f.Applies(Model(0)));
    }

    /// <summary>
    /// Vigotas biapoiadas com um nó da viga entre duas delas (a divisa das lajes do outro lado): a malha ganha ali uma linha de nós
    /// que só 1/1000 da flexão da capa segura. A flecha é a das vigotas e não muda com a divisa; é a de uma vigota biapoiada,
    /// 5·q·s·L⁴/(384·E·I) (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3). Vale o mesmo para o mapa de deslocamentos e, na
    /// alveolar e no steel deck, para o maior deslocamento.
    /// </summary>
    [Theory]
    [InlineData(SlabType.Lattice)]
    [InlineData(SlabType.HollowCore)]
    [InlineData(SlabType.SteelDeck)]
    public void Deflection_of_pinned_joists_ignores_topping_nodes_between_them(SlabType type)
    {
        const double L = 3, B = 4, S = 0.5;
        (double Slab, double Map, double Peak, double Raw) Solve(double? cut)
        {
            var m = new StructuralModel();
            double[] xs = cut is { } c ? [0, c, B] : [0, B];
            var beam = new Section("V 20x100", 0.2, 0.2 / 12, 6.67e-4, 2e-3);
            var id = 1;
            foreach (var y in new[] { 0, L })
            {
                var line = xs.Select(x => m.AddNode(id++, x, y, 3)).ToList();
                foreach (var (a, b) in line.Zip(line.Skip(1)))
                    m.AddMember(new Member(id++, a, b, beam, C30));
                foreach (var t in new[] { line[0], line[^1] })
                {
                    var foot = m.AddNode(id++, t.X, t.Y, 0);
                    m.AddSupport(Support.Fixed(foot));
                    m.AddMember(new Member(id++, foot, t, new Section("P 50x50", 0.25, 5.2e-3, 5.2e-3, 8.8e-3), C30));
                }
            }

            var dir = new Vector3(0, 1, 0);
            m.SetPlate(new Plate(1, [new(0, 0, 3), new(B, 0, 3), new(B, L, 3), new(0, L, 3)], 0.14, C30, 0.5)
            {
                Name = "L1", LocalAxisX = dir,
                System = type == SlabType.Lattice
                    ? new SlabSystem(type) { Direction = dir, RibSpacing = S, RibWidth = 0.09, TotalHeight = 0.14, Topping = 0.05, Product = "TR 08644", PinnedRibs = true }
                    : new SlabSystem(type) { Direction = dir, Product = "teste", StripWidth = S, InertiaPerMeter = 1e-4, SelfWeight = 2, Topping = 0.05 },
            });
            var g = new LoadCase("G");
            g.Add(new PlatePressure(1, -1));
            m.AddLoadCase(g);
            foreach (var (name, kind) in new[] { ("ELU", CombinationKind.UltimateNormal), ("QP", CombinationKind.ServiceQuasiPermanent), ("CF", CombinationKind.ServiceFrequent) })
                m.AddCombination(new LoadCombination(name, [(g, 1.0)]) { Kind = kind });
            var set = Run(m);
            Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
            var state = set.States.First(x => x.Name == "QP");
            return (type == SlabType.Lattice ? Assert.Single(SlabChecks.Ribbed(m, set)).Service!.SlabDeflection!.Value : 0,
                ShellMaps.Build(set.Model, state, ShellMapQuantity.Displacement)!.Max,
                Reacao.Editor.Assistant.AssistantReports.MaxDisplacement(state, set.Model),
                set.Model!.Nodes.Max(n => Math.Abs(state.State!.Displacement(n.Id).Uz)));
        }

        var (plain, split) = (Solve(null), Solve(2.0));
        Assert.True(split.Raw > 1.2 * plain.Peak, $"a divisa tem de criar nós soltos: {split.Raw} contra {plain.Peak}");
        Assert.InRange(split.Map, 0.95 * plain.Map, 1.05 * plain.Map);
        Assert.InRange(split.Peak, 0.95 * plain.Peak, 1.05 * plain.Peak);
        Assert.InRange(split.Slab, 0.95 * plain.Slab, 1.05 * plain.Slab);
        if (type != SlabType.Lattice)
            return;
        // Não fissurada: imediata × (1 + αf); T de 50 × 5 + 9 × 9 cm.
        var (af, aw) = (S * 0.05, 0.09 * 0.09);
        var yg = (af * 0.025 + aw * 0.095) / (af + aw);
        var i = S * Math.Pow(0.05, 3) / 12 + af * Math.Pow(yg - 0.025, 2) + 0.09 * Math.Pow(0.09, 3) / 12 + aw * Math.Pow(0.095 - yg, 2);
        var closed = 5 * 1 * S * Math.Pow(L, 4) / (384 * E * i) * (1 + Reacao.Codes.Concrete.Beams.BeamDeflection.CreepFactor(1));
        Assert.InRange(plain.Slab, 0.9 * closed, 1.2 * closed);
    }

    [Fact]
    public void Unbonded_increase_uses_the_span_between_the_column_lines_around_the_station()
    {
        // 17.2.2 c: ℓ é o vão de cada estação; fora das linhas (balanço) fica ∞, o acréscimo menor.
        double[] lines = [0, 6, 14];
        Assert.Equal(6, SlabChecks.SpanAt(lines, 2.5), 12);
        Assert.Equal(8, SlabChecks.SpanAt(lines, 10), 12);
        Assert.True(double.IsPositiveInfinity(SlabChecks.SpanAt(lines, 15)));
        Assert.True(double.IsPositiveInfinity(SlabChecks.SpanAt([], 1)));
    }
}
