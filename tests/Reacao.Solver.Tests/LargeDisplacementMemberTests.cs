using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barras na análise de grandes deslocamentos: divisão pela análise com cargas no vão e esforços ao longo da barra,
/// base elástica distribuída, trecho rígido com giro finito; e, na construção em etapas, peso próprio com cascas
/// fora da estrutura e nós novos que acompanham a deformada.
/// </summary>
public class LargeDisplacementMemberTests
{
    private const double E = 2e8, I = 8e-5, A = 0.01;
    private static readonly Material Steel = new("aço", E, 0, 7.7e7);
    private readonly ITestOutputHelper _out;

    public LargeDisplacementMemberTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Viga biapoiada (uma barra) com carga uniforme, dividida pela análise em oito trechos. Com carga pequena: no meio
    /// M = qL²/8 e flecha 5qL⁴/384EI (Gere, Mecânica dos Materiais, apêndice G). Com carga grande na viga
    /// biengastada (efeito de membrana), a barra dividida tem de dar o mesmo que o modelo feito com oito barras.
    /// </summary>
    [Fact]
    public void Barra_dividida_com_carga_no_vao_e_esforcos_ao_longo_dela()
    {
        const double length = 8, q = 1e-3;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("viga", A, I), Steel));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var small = LargeDisplacementAnalysis.Run(model, new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)), steps: 1, memberDivisions: 8)[^1];
        var middle = small.Stations[1][4];
        _out.WriteLine($"biapoiada: M no meio {middle.Moment:E6} (qL²/8 = {q * length * length / 8:E6}); flecha {middle.Uz:E6} ({-5 * q * Math.Pow(length, 4) / (384 * E * I):E6})");
        Assert.Equal(9, small.Stations[1].Count);
        Near(length / 2, middle.X, relative: 1e-12);
        Near(q * length * length / 8, middle.Moment, relative: 1e-5);
        Near(-5 * q * Math.Pow(length, 4) / (384 * E * I), middle.Uz, relative: 1e-5);
        Near(q * length / 2, small.Reactions[1].Fz, relative: 1e-8);

        // Grande: biengastada com carga que dá flecha da ordem da altura de uma seção esbelta.
        const double big = 3000;
        var one = StructuralModel.Plane();
        var c = one.AddPlaneNode(1, 0, 0);
        var d = one.AddPlaneNode(2, length, 0);
        var single = one.AddMember(new Member(1, c, d, Section.Plane("viga", A, I), Steel));
        one.AddSupport(Support.Fixed(c));
        one.AddSupport(Support.Fixed(d));
        var divided = LargeDisplacementAnalysis.Run(one, new LoadCase("q").Add(new MemberUniformLoad(single, LoadDirection.GlobalZ, -big)), steps: 8, memberDivisions: 8)[^1];

        var many = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 9).Select(i => many.AddPlaneNode(i + 1, length * i / 8, 0)).ToArray();
        var lc = new LoadCase("q");
        for (var i = 0; i < 8; i++)
        {
            lc.Add(new MemberUniformLoad(many.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Section.Plane("viga", A, I), Steel)), LoadDirection.GlobalZ, -big));
        }

        many.AddSupport(Support.Fixed(nodes[0]));
        many.AddSupport(Support.Fixed(nodes[8]));
        var explicitModel = LargeDisplacementAnalysis.Run(many, lc, steps: 8)[^1];
        _out.WriteLine($"biengastada grande: flecha {divided.Stations[1][4].Uz:F6} (oito barras {explicitModel.Displacements[5].Uz:F6}); N {divided.Stations[1][4].Axial:F2}");
        Assert.True(Math.Abs(explicitModel.Displacements[5].Uz) > 0.1);
        Near(explicitModel.Displacements[5].Uz, divided.Stations[1][4].Uz, relative: 1e-8);
        Near(explicitModel.Members[5].Axial, divided.Stations[1][4].Axial, relative: 1e-7);
        // Na estação vale o momento verdadeiro: o da barra corrotacional mais o de engastamento do trecho, −q·l²/12.
        Near(explicitModel.Members[5].MomentStart - big * 1.0 * 1.0 / 12, divided.Stations[1][4].Moment, relative: 1e-7);
    }

    /// <summary>
    /// Barra de seção variável dividida pela análise de grandes deslocamentos: balanço retangular de altura 0,6 m no
    /// engaste e 0,3 m na ponta (inércia pela lei cúbica). Com carga pequena, a flecha da ponta é a da análise linear
    /// da barra variável (validada pelo SAP2000 e pelo McKenzie); com carga grande, a barra dividida em oito trechos dá o
    /// mesmo que o modelo feito com oito barras variáveis explícitas.
    /// </summary>
    [Fact]
    public void Barra_de_secao_variavel_dividida_em_grandes_deslocamentos()
    {
        const double length = 6, width = 0.2;
        static Section Rect(double h) => Section.Plane($"h{h:0.###}", width * h, width * h * h * h / 12);
        static double Depth(double t) => 0.6 + (0.3 - 0.6) * t;

        StructuralModel Single(out Member bar)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var b = model.AddPlaneNode(2, length, 0);
            bar = model.AddMember(new Member(1, a, b, Rect(0.6), Steel) { SectionAtEnd = Rect(0.3), InertiaVariation = InertiaVariation.Cubic });
            model.AddSupport(Support.Fixed(a));
            return model;
        }

        var one = Single(out _);
        const double small = 1;
        var linear = LinearStaticAnalysis.Run(one, new LoadCase("P").Add(new NodalLoad(one.Nodes.Last(), Fz: -small)));
        var smallStep = LargeDisplacementAnalysis.Run(one, new LoadCase("P").Add(new NodalLoad(one.Nodes.Last(), Fz: -small)), steps: 1, memberDivisions: 8)[^1];
        _out.WriteLine($"carga pequena: flecha {smallStep.Displacements[2].Uz:E6} (linear {linear.Displacement(2).Uz:E6})");
        Near(linear.Displacement(2).Uz, smallStep.Displacements[2].Uz, relative: 1e-5);

        const double big = 15000;
        var divided = LargeDisplacementAnalysis.Run(one, new LoadCase("P").Add(new NodalLoad(one.Nodes.Last(), Fz: -big)), steps: 10, memberDivisions: 8)[^1];
        var many = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 9).Select(i => many.AddPlaneNode(i + 1, length * i / 8, 0)).ToArray();
        for (var i = 0; i < 8; i++)
        {
            many.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Rect(Depth(i / 8.0)), Steel)
            {
                SectionAtEnd = Rect(Depth((i + 1) / 8.0)), InertiaVariation = InertiaVariation.Cubic,
            });
        }

        many.AddSupport(Support.Fixed(nodes[0]));
        var explicitModel = LargeDisplacementAnalysis.Run(many, new LoadCase("P").Add(new NodalLoad(nodes[8], Fz: -big)), steps: 10)[^1];
        _out.WriteLine($"carga grande: ponta Uz {divided.Displacements[2].Uz:F6}, Ux {divided.Displacements[2].Ux:F6} (oito barras {explicitModel.Displacements[9].Uz:F6}, {explicitModel.Displacements[9].Ux:F6})");
        Assert.True(Math.Abs(divided.Displacements[2].Uz) > 0.25 * length, "A carga grande precisa dar giro finito.");
        Near(explicitModel.Displacements[9].Uz, divided.Displacements[2].Uz, relative: 1e-7);
        Near(explicitModel.Displacements[9].Ux, divided.Displacements[2].Ux, relative: 1e-7);
    }

    /// <summary>
    /// Base elástica distribuída: viga livre sobre base de Winkler com carga uniforme. Dividida pela análise, a base
    /// fica espalhada pelos nós internos: o recalque é w = q/k em todo o comprimento, sem esforços (Hetényi, Beams on
    /// Elastic Foundation, cap. 2, citado de memória), e a barra dividida dá o mesmo que o modelo com as barras
    /// explícitas, também com uma carga concentrada no meio.
    /// </summary>
    [Fact]
    public void Base_elastica_distribuida_pela_divisao_da_barra()
    {
        const double length = 6, kz = 5e3, q = 20, p = 30;
        var foundation = new ElasticFoundation(Kz: kz);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("viga", A, I), Steel) { Foundation = foundation });
        model.AddSupport(new Support(a, new[] { true, false, false, false, false, false }));
        var uniform = LargeDisplacementAnalysis.Run(model, new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)), steps: 2, memberDivisions: 12)[^1];
        foreach (var station in uniform.Stations[1])
        {
            // As molas ficam nos nós dos trechos: perto das pontas livres sobra uma flexão pequena.
            Near(-q / kz, station.Uz, relative: 0.02);
            Near(0, station.Moment, absolute: 0.01 * q * length * length / 8);
        }

        var lc = new LoadCase("P").Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -p, length / 2));
        var divided = LargeDisplacementAnalysis.Run(model, lc, steps: 2, memberDivisions: 12)[^1];
        var many = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 13).Select(i => many.AddPlaneNode(i + 1, length * i / 12, 0)).ToArray();
        for (var i = 0; i < 12; i++)
        {
            many.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Section.Plane("viga", A, I), Steel) { Foundation = foundation });
        }

        many.AddSupport(new Support(nodes[0], new[] { true, false, false, false, false, false }));
        var explicitModel = LargeDisplacementAnalysis.Run(many, new LoadCase("P").Add(new NodalLoad(nodes[6], Fz: -p)), steps: 2)[^1];
        _out.WriteLine($"base elástica: flecha sob a carga {divided.Stations[1][6].Uz:E6} (barras explícitas {explicitModel.Displacements[7].Uz:E6})");
        Near(explicitModel.Displacements[7].Uz, divided.Stations[1][6].Uz, relative: 1e-9);
        Near(explicitModel.Displacements[1].Uz, divided.Displacements[1].Uz, relative: 1e-9);
    }

    /// <summary>
    /// Trecho rígido com giro finito. (1) Com carga pequena, pórtico com trechos rígidos nos pilares e na viga dá o
    /// mesmo que a análise linear, no plano e no espaço. (2) Balanço com trecho rígido na base e giro de 90° imposto
    /// no engaste: tudo gira como corpo rígido, a ponta vai para (−L, −L) em relação à posição inicial e não há
    /// esforço. (3) Com carga grande, a barra com trecho rígido dá o mesmo que o modelo com um nó a mais e um corpo
    /// rígido.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trecho_rigido_com_giro_finito(bool space)
    {
        const double height = 3, span = 5, arm = 0.4;
        var sec = new Section("perfil", A, I, I / 2, 1e-5);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, height);
        var n3 = model.AddNode(3, span, 0, height);
        var n4 = model.AddNode(4, span, 0, 0);
        model.AddMember(new Member(1, n1, n2, sec, Steel) { OffsetAtEnd = new Vector3(0, 0, -arm) });
        model.AddMember(new Member(2, n2, n3, sec, Steel) { OffsetAtStart = new Vector3(arm, 0, 0), OffsetAtEnd = new Vector3(-arm, 0, 0) });
        model.AddMember(new Member(3, n4, n3, sec, Steel) { OffsetAtEnd = new Vector3(0, 0, -arm) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var lc = new LoadCase("H").Add(new NodalLoad(n2, Fx: 1e-3, Fy: space ? 5e-4 : 0)).Add(new NodalLoad(n3, Fz: -2e-3));
        var linear = LinearStaticAnalysis.Run(model, lc);
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 1)[^1];
        Near(linear.Displacement(3).Ux, large.Displacements[3].Ux, relative: 1e-5);
        Near(linear.Displacement(3).Uz, large.Displacements[3].Uz, relative: 1e-5);
        Near(linear.Displacement(2).Ry, large.Displacements[2].Ry, relative: 1e-5);
        if (space)
        {
            Near(linear.Displacement(3).Uy, large.Displacements[3].Uy, relative: 1e-5);
        }

        // (2) Giro de corpo rígido.
        const double length = 4;
        var rigid = space ? new StructuralModel() : StructuralModel.Plane();
        var r1 = rigid.AddNode(1, 0, 0, 0);
        var r2 = rigid.AddNode(2, length, 0, 0);
        rigid.AddMember(new Member(1, r1, r2, sec, Steel) { OffsetAtStart = new Vector3(1, 0, 0) });
        rigid.AddSupport(Support.Fixed(r1));
        var turned = LargeDisplacementAnalysis.Run(rigid, new LoadCase("giro").Add(new SupportDisplacement(r1, Ry: Math.PI / 2)), steps: 6)[^1];
        _out.WriteLine($"{(space ? "espaço" : "plano")}: ponta depois do giro ({turned.Displacements[2].Ux:F6}; {turned.Displacements[2].Uz:F6}); M = {turned.Members[1].MomentStart:E2}");
        Near(-length, turned.Displacements[2].Ux, relative: 1e-9);
        Near(-length, turned.Displacements[2].Uz, relative: 1e-9);
        Near(0, turned.Members[1].Axial, absolute: 1e-6);
        Near(0, turned.Members[1].MomentStart, absolute: 1e-6);

        // (3) Carga grande: trecho rígido próprio contra nó a mais com corpo rígido.
        var load = space ? 700.0 : 1500.0;
        var withOffset = space ? new StructuralModel() : StructuralModel.Plane();
        var o1 = withOffset.AddNode(1, 0, 0, 0);
        var o2 = withOffset.AddNode(2, length, 0, 0);
        withOffset.AddMember(new Member(1, o1, o2, sec, Steel) { OffsetAtStart = new Vector3(1, 0, 0) });
        withOffset.AddSupport(Support.Fixed(o1));
        LoadCase Tip(Node n) => new LoadCase("P").Add(new NodalLoad(n, Fz: -load, Fy: space ? 0.4 * load : 0));
        var a = LargeDisplacementAnalysis.Run(withOffset, Tip(o2), steps: 20)[^1];

        var withBody = space ? new StructuralModel() : StructuralModel.Plane();
        var b1 = withBody.AddNode(1, 0, 0, 0);
        var b2 = withBody.AddNode(2, length, 0, 0);
        var b3 = withBody.AddNode(3, 1, 0, 0);
        withBody.AddMember(new Member(1, b3, b2, sec, Steel));
        withBody.AddSupport(Support.Fixed(b1));
        withBody.AddRigidBody("trecho", b1, b3);
        var b = LargeDisplacementAnalysis.Run(withBody, Tip(b2), steps: 20)[^1];
        _out.WriteLine($"  carga grande: ponta Uz {a.Displacements[2].Uz:F6} (corpo rígido {b.Displacements[2].Uz:F6})");
        Assert.True(Math.Abs(a.Displacements[2].Uz) > 0.25);
        Near(b.Displacements[2].Uz, a.Displacements[2].Uz, relative: 1e-7);
        Near(b.Displacements[2].Ux, a.Displacements[2].Ux, relative: 1e-7);
        Near(b.Reactions[1].My, a.Reactions[1].My, relative: 1e-7);
        if (space)
        {
            Near(b.Displacements[2].Uy, a.Displacements[2].Uy, relative: 1e-7);
        }
    }

    /// <summary>
    /// Peso próprio numa etapa com cascas ainda fora da estrutura: só as partes que existem pesam. Laje de duas
    /// cascas apoiadas em todos os nós; na etapa 1 só a primeira está na estrutura e a reação vertical é o peso dela; na
    /// etapa 2 entra a segunda e a carga da etapa (o peso próprio de novo) soma o peso das duas.
    /// </summary>
    [Fact]
    public void Peso_proprio_com_cascas_fora_da_estrutura()
    {
        const double gamma = 25, t = 0.1, side = 1;
        var model = new StructuralModel();
        var mat = new Material("concreto", 25e6, gamma, 25e6 / 2.4);
        var nodes = new Node[3, 2];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                nodes[i, j] = model.AddNode(10 * i + j + 1, i * side, j * side, 0);
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, true, false, false, true }));
            }
        }

        var first = model.AddShell(new ShellElement(1, nodes[0, 0], nodes[1, 0], nodes[1, 1], nodes[0, 1], t, mat));
        var second = model.AddShell(new ShellElement(2, nodes[1, 0], nodes[2, 0], nodes[2, 1], nodes[1, 1], t, mat));
        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("1") { AddShells = new[] { first }, Loads = new LoadCase("pp", includeSelfWeight: true) },
            new ConstructionStage("2") { AddShells = new[] { second }, Loads = new LoadCase("pp", includeSelfWeight: true) },
        });
        double Vertical(int s) => model.Supports.Sum(sp => stages[s].Reactions[sp.Node.Id].Fz);
        var weight = gamma * t * side * side;
        _out.WriteLine($"peso próprio: {Vertical(0):F4} ({weight:F4}); {Vertical(1):F4} ({3 * weight:F4})");
        Near(weight, Vertical(0), relative: 1e-8);
        Near(3 * weight, Vertical(1), relative: 1e-8);
    }

    /// <summary>
    /// Montagem em balanço sucessivo: o primeiro segmento recebe um momento na ponta e gira θ = M·L/EI. O segundo
    /// entra sem esforço na tangente da deformada: o nó novo vai para a ponta do primeiro mais L·(cos θ, −sen θ), com
    /// o mesmo giro. Sem o acompanhamento, o nó novo ficaria na posição inicial e o segmento entraria inclinado.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_novo_acompanha_a_deformada(bool space)
    {
        const double length = 3, moment = 2;
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, length, 0, 0);
        var n3 = model.AddNode(3, 2 * length, 0, 0);
        var sec = new Section("perfil", A, I, I, 1e-5);
        var s1 = model.AddMember(new Member(1, n1, n2, sec, Steel));
        var s2 = model.AddMember(new Member(2, n2, n3, sec, Steel));
        model.AddSupport(Support.Fixed(n1));
        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("segmento 1") { Add = new[] { s1 }, Loads = new LoadCase("M").Add(new NodalLoad(n2, My: moment)) },
            new ConstructionStage("segmento 2") { Add = new[] { s2 } },
        });

        var theta = stages[0].Displacements[2].Ry;
        var tip = stages[0].Displacements[2];
        var next = stages[1].Displacements[3];
        _out.WriteLine($"{(space ? "espaço" : "plano")}: giro {theta:F6} (M·L/EI = {moment * length / (E * I):F6}); nó novo ({next.Ux:F6}; {next.Uz:F6})");
        Near(moment * length / (E * I), theta, relative: 1e-3);
        Near(tip.Ux + length * (Math.Cos(theta) - 1), next.Ux, relative: 1e-9, absolute: 1e-12);
        Near(tip.Uz - length * Math.Sin(theta), next.Uz, relative: 1e-9);
        Near(theta, next.Ry, relative: 1e-9);
        Near(0, stages[1].Members[2].Axial, absolute: 1e-8);
        Near(0, stages[1].Members[2].MomentStart, absolute: 1e-8);

        var fixedNodes = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("segmento 1") { Add = new[] { s1 }, Loads = new LoadCase("M").Add(new NodalLoad(n2, My: moment)) },
            new ConstructionStage("segmento 2") { Add = new[] { s2 } },
        }, newNodesFollow: false);
        Near(0, fixedNodes[1].Displacements[3].Uz, absolute: 1e-12);
    }
}
