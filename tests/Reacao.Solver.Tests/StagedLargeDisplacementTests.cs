using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Construção em etapas com grandes deslocamentos: barras que entram sem esforço na posição deformada e saem
/// devolvendo o esforço ao resto da estrutura. Soluções fechadas de estática na posição deformada e, para cargas
/// pequenas, o Exemplo 1-027 do manual de verificação do SAP2000 (Construction Sequence Loading).
/// </summary>
public class StagedLargeDisplacementTests
{
    private readonly ITestOutputHelper _out;

    public StagedLargeDisplacementTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Dois tirantes em linha (um acima e um abaixo do nó carregado), com deformação de 10%. Etapa 1: só o de cima,
    /// carga P: desce P/k (k = EA/L). Etapa 2: entra o de baixo, sem esforço, já com o nó deslocado, e mais P2: os
    /// dois dividem só o acréscimo, descida de P2/(2k), N de cima = P + P2/2, N de baixo = −P2/2. Etapa 3: sai o de
    /// cima e o de baixo fica com tudo, N = −(P + P2); medido do comprimento com que entrou, o nó desce mais
    /// (P + P2/2)/k. Sem o registro da posição de entrada, o de baixo já nasceria comprimido de P/k.
    /// </summary>
    [Fact]
    public void Tirante_que_entra_na_posicao_deformada()
    {
        const double length = 2.0, area = 1e-3, e = 2e8, p = 2e4, p2 = 1e4;
        var k = e * area / length;
        var mat = new Material("aço", e);
        var sec = Section.Plane("tirante", area, 1e-8);
        var model = StructuralModel.Plane();
        var top = model.AddPlaneNode(1, 0, length);
        var mid = model.AddPlaneNode(2, 0, 0);
        var bottom = model.AddPlaneNode(3, 0, -length);
        var upper = model.AddMember(new Member(1, top, mid, sec, mat, MemberBehavior.Truss));
        var lower = model.AddMember(new Member(2, mid, bottom, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(top));
        model.AddSupport(Support.Pinned(bottom));
        model.AddSupport(Support.RollerX(mid));

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("1") { Add = new[] { upper }, Loads = new LoadCase("P").Add(new NodalLoad(mid, Fz: -p)) },
            new ConstructionStage("2") { Add = new[] { lower }, Loads = new LoadCase("P2").Add(new NodalLoad(mid, Fz: -p2)) },
            new ConstructionStage("3") { Remove = new[] { upper } },
        });

        Near(-p / k, stages[0].Displacements[2].Uz, relative: 1e-9);
        Assert.True(p / k > 0.09 * length);
        Near(p, stages[0].Members[1].Axial, relative: 1e-9);
        Near(0, stages[0].Members[2].Axial, absolute: 1e-9);
        Near(0, stages[0].Reactions[3].Fz, absolute: 1e-6);

        Near(-(p + p2 / 2) / k, stages[1].Displacements[2].Uz, relative: 1e-9);
        Near(p + p2 / 2, stages[1].Members[1].Axial, relative: 1e-9);
        Near(-p2 / 2, stages[1].Members[2].Axial, relative: 1e-9);
        Near(p + p2 / 2, stages[1].Reactions[1].Fz, relative: 1e-9);
        Near(p2 / 2, stages[1].Reactions[3].Fz, relative: 1e-9);

        Near(-(p + p + p2) / k, stages[2].Displacements[2].Uz, relative: 1e-9);
        Near(0, stages[2].Members[1].Axial, absolute: 1e-9);
        Near(-(p + p2), stages[2].Members[2].Axial, relative: 1e-9);
        Near(p + p2, stages[2].Reactions[3].Fz, relative: 1e-9);
        Near(0, stages[2].Reactions[1].Fz, absolute: 1e-6);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-027 (Construction Sequence Loading), com as cargas divididas por mil: com deslocamentos
    /// pequenos a análise em etapas com grandes deslocamentos tem de repetir a linear em etapas (que confere com o
    /// cálculo manual do exemplo: flechas −0,42404; −0,43617; −0,53005 in para as cargas inteiras).
    /// </summary>
    [Fact]
    public void SAP2000_1_027_com_cargas_pequenas_repete_a_analise_linear_em_etapas()
    {
        const double factor = 1e-3;
        var mat = new Material("1-027", 29900, 0, 11500);
        var beamSection = Section.Plane("W36X150", 44.2, 9040, 22.4375);
        var hangerSection = Section.Plane("W4X13", 3.83, 0.01);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 144);
        var n2 = model.AddPlaneNode(2, 144, 144);
        var n3 = model.AddPlaneNode(3, 144, 72);
        var n4 = model.AddPlaneNode(4, 144, 0);
        var beam = model.AddMember(new Member(1, n1, n2, beamSection, mat));
        var upper = model.AddMember(new Member(2, n2, n3, hangerSection, mat));
        var lower = model.AddMember(new Member(3, n3, n4, hangerSection, mat));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n4));
        var sequence = new[]
        {
            new ConstructionStage("1") { Add = new[] { beam }, Loads = new LoadCase("100").Add(new NodalLoad(n2, Fz: -100 * factor)) },
            new ConstructionStage("2") { Add = new[] { upper, lower }, Loads = new LoadCase("25").Add(new NodalLoad(n3, Fz: -25 * factor)) },
            new ConstructionStage("3") { Remove = new[] { lower } },
        };

        var linear = StagedConstructionAnalysis.Run(model, sequence);
        var large = LargeDisplacementAnalysis.RunStaged(model, sequence, stepsPerStage: 1);

        var expected = new[] { -0.42404, -0.43617, -0.53005 };
        for (var s = 0; s < 3; s++)
        {
            _out.WriteLine($"etapa {s + 1}: flecha {large[s].Displacements[2].Uz:E6} (linear {linear[s].Displacement(2).Uz:E6})");
            Near(expected[s] * factor, linear[s].Displacement(2).Uz, relative: 1e-5);
            Near(linear[s].Displacement(2).Uz, large[s].Displacements[2].Uz, relative: 1e-4);
            Near(linear[s].Reaction(1).Fz, large[s].Reactions[1].Fz, relative: 1e-4);
        }

        Near(-22.14104 * factor, large[1].Members[3].Axial, relative: 1e-4);
        Near(0, large[2].Members[3].Axial, absolute: 1e-12);
        Near(25 * factor, large[2].Members[2].Axial, relative: 1e-4);
    }

    /// <summary>
    /// Viga que entra num pilar já fletido (giro do topo perto de 0,5 rad): no instante da entrada ela não tem
    /// esforço e nada se move, embora os seus nós já estejam deslocados e girados; a carga seguinte encontra a
    /// estrutura mais rígida, e ao sair a viga o pilar volta à resposta de pilar isolado com a carga total. No
    /// plano e no espaço (com carga nas duas direções horizontais).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Viga_que_entra_num_pilar_ja_fletido(bool space)
    {
        const int elements = 8;
        const double height = 3.0, span = 4.0, load = 60.0;
        var mat = new Material("aço", 2e8, 0, 7.7e7);
        var sec = new Section("perfil", 4e-3, 2e-6, 3e-6, 1e-6);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddNode(i + 1, 0, 0, height * i / elements)).ToArray();
        var column = Enumerable.Range(0, elements).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat))).ToArray();
        var far = model.AddNode(100, span, 0, height);
        var beam = model.AddMember(new Member(100, nodes[^1], far, sec, mat));
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Pinned(far));
        var top = nodes[^1];
        LoadCase Push() => new LoadCase("H").Add(new NodalLoad(top, Fx: load, Fy: space ? 0.5 * load : 0));

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("pilar") { Add = column, Loads = Push() },
            new ConstructionStage("viga") { Add = new[] { beam } },
            new ConstructionStage("carga") { Loads = Push() },
            new ConstructionStage("sem viga") { Remove = new[] { beam } },
        }, stepsPerStage: 8);

        var alone = new StructuralModel();
        if (!space)
        {
            alone = StructuralModel.Plane();
        }

        var aloneNodes = Enumerable.Range(0, elements + 1).Select(i => alone.AddNode(i + 1, 0, 0, height * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            alone.AddMember(new Member(i + 1, aloneNodes[i], aloneNodes[i + 1], sec, mat));
        }

        alone.AddSupport(Support.Fixed(aloneNodes[0]));
        NodalLoad Tip(double factor) => new(aloneNodes[^1], Fx: factor * load, Fy: space ? 0.5 * factor * load : 0);
        var once = LargeDisplacementAnalysis.Run(alone, new LoadCase("H").Add(Tip(1)), steps: 8)[^1];
        var twice = LargeDisplacementAnalysis.Run(alone, new LoadCase("2H").Add(Tip(2)), steps: 16)[^1];

        var d0 = stages[0].Displacements[top.Id];
        _out.WriteLine($"{(space ? "espaço" : "plano")}: topo Ux={d0.Ux:F4} Uy={d0.Uy:F4} Ry={d0.Ry:F4}; com viga Ux={stages[2].Displacements[top.Id].Ux:F4}; sem viga Ux={stages[3].Displacements[top.Id].Ux:F4} (pilar isolado {twice.Displacements[top.Id].Ux:F4})");
        Assert.True(Math.Abs(d0.Ry) > 0.3);
        Near(once.Displacements[top.Id].Ux, d0.Ux, relative: 1e-7);

        // A viga entra sem esforço e sem mexer em nada.
        var d1 = stages[1].Displacements[top.Id];
        Near(d0.Ux, d1.Ux, relative: 1e-8);
        Near(d0.Uz, d1.Uz, relative: 1e-8);
        Near(d0.Ry, d1.Ry, relative: 1e-8);
        Near(0, stages[1].Members[100].Axial, absolute: 1e-6);
        Near(0, stages[1].Members[100].MomentStart, absolute: 1e-6);
        Near(0, stages[1].Reactions[100].Fx, absolute: 1e-6);

        // Com a viga, o acréscimo de carga desloca bem menos do que no pilar isolado, e a viga trabalha.
        var d2 = stages[2].Displacements[top.Id];
        Assert.True(Math.Abs(d2.Ux - d0.Ux) < 0.3 * Math.Abs(twice.Displacements[top.Id].Ux - d0.Ux));
        Assert.True(Math.Abs(stages[2].Members[100].Axial) > 0.5 * load);
        Near(-2 * load, stages[2].Reactions[1].Fx + stages[2].Reactions[100].Fx, relative: 1e-7);

        // Sem a viga, o pilar responde como se nunca tivesse tido viga (material elástico: não depende do caminho).
        var d3 = stages[3].Displacements[top.Id];
        Near(twice.Displacements[top.Id].Ux, d3.Ux, relative: 1e-6);
        Near(twice.Displacements[top.Id].Uz, d3.Uz, relative: 1e-6);
        Near(twice.Displacements[top.Id].Uy, d3.Uy, relative: 1e-6, absolute: 1e-9);
        Near(0, stages[3].Members[100].Axial, absolute: 1e-12);
    }

    private static double Solve(Func<double, double> f, double lo, double hi)
    {
        var sign = Math.Sign(f(lo));
        for (var i = 0; i < 200; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (Math.Sign(f(mid)) == sign)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return 0.5 * (lo + hi);
    }

    /// <summary>
    /// Sólidos que entram e saem: dois blocos em série (ν = 0, material de Saint-Venant–Kirchhoff), presos nas duas
    /// pontas, com a força na seção do meio. Força nominal da barra na formulação lagrangiana total:
    /// N(λ) = A0·λ·E·(λ² − 1)/2 (Bathe, Finite Element Procedures, 1996, cap. 6). Etapa 1: só o bloco A, força P,
    /// N(λ1) = P. Etapa 2: entra o bloco B, sem tensão, com a forma que os seus nós têm nesse instante (comprimento
    /// 1 − u1). Etapa 3: mais P2, N_A(1 + u) − N_B((1 − u)/(1 − u1)) = P + P2. Etapa 4: sai o bloco A e o B fica com
    /// tudo, −N_B = P + P2.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Solidos_que_entram_na_forma_deformada(SolidMeshType type)
    {
        const double e = 1000, side = 0.5, p = 20, p2 = 10;
        var area = side * side;
        var model = new StructuralModel();
        SolidMesher.Box(model, new Vector3(0, 0, 0), new Vector3(2, side, side), 2, 1, 1, new Material("svk", e, 0, e / 2), type);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9 || n.X > 2 - 1e-9))
        {
            model.AddSupport(new Support(n, new[] { true, true, true, false, false, false }));
        }

        var first = model.Solids.Where(so => so.Nodes.Average(n => n.X) < 1).ToArray();
        var second = model.Solids.Where(so => so.Nodes.Average(n => n.X) > 1).ToArray();
        LoadCase Pull(double force)
        {
            var lc = new LoadCase("puxa");
            foreach (var so in first)
            {
                for (var f = 0; f < so.Faces.Count; f++)
                {
                    if (so.Faces[f].All(i => Math.Abs(so.Nodes[i].X - 1) < 1e-9))
                    {
                        // Pressão positiva comprime: tração é pressão negativa.
                        lc.Add(new SolidPressure(so, f, -force / area));
                    }
                }
            }

            return lc;
        }

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("A") { Loads = Pull(p) },
            new ConstructionStage("entra B") { AddSolids = second },
            new ConstructionStage("P2") { Loads = Pull(p2) },
            new ConstructionStage("sai A") { RemoveSolids = first },
        }, stepsPerStage: 4,
            // Com tetraedros lineares o caminho com plasticidade é exercitado com um escoamento que nunca é atingido.
            solidMaterials: type == SolidMeshType.LinearTetrahedra ? model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(1e9)) : null);

        double N(double stretch) => area * stretch * e * (stretch * stretch - 1) / 2;
        var u1 = Solve(u => N(1 + u) - p, 0, 0.5);
        var u3 = Solve(u => N(1 + u) - N((1 - u) / (1 - u1)) - (p + p2), 0, 0.5);
        var u4 = Solve(u => -N((1 - u) / (1 - u1)) - (p + p2), 0, 1 - 0.6 * (1 - u1));
        var middle = model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).ToArray();
        double Ux(int stage) => middle.Average(n => stages[stage].Displacements[n.Id].Ux);
        double Left(int stage) => model.Nodes.Where(n => n.X < 1e-9).Sum(n => stages[stage].Reactions[n.Id].Fx);
        double Right(int stage) => model.Nodes.Where(n => n.X > 2 - 1e-9).Sum(n => stages[stage].Reactions[n.Id].Fx);
        _out.WriteLine($"{type}: u = {Ux(0):F6} ({u1:F6}); {Ux(2):F6} ({u3:F6}); {Ux(3):F6} ({u4:F6})");

        Near(u1, Ux(0), relative: 1e-7);
        Assert.True(u1 > 0.05);
        Near(-p, Left(0), relative: 1e-8);
        Near(0, Right(0), absolute: 1e-9);

        // B entra sem tensão e nada se move.
        Near(u1, Ux(1), relative: 1e-7);
        Near(0, stages[1].Solids[second[0].Id].Sx, absolute: 1e-9);
        Near(0, Right(1), absolute: 1e-9);

        Near(u3, Ux(2), relative: 1e-7);
        Near(-N(1 + u3), Left(2), relative: 1e-7);
        Near(N((1 - u3) / (1 - u1)), Right(2), relative: 1e-7);
        Near(N((1 - u3) / (1 - u1)) / area, stages[2].Solids[second[0].Id].Sx, relative: 1e-7);

        Near(u4, Ux(3), relative: 1e-7);
        Near(0, Left(3), absolute: 1e-9);
        Near(-(p + p2), Right(3), relative: 1e-8);
        Near(0, stages[3].Solids[first[0].Id].Sx, absolute: 1e-12);
    }

    /// <summary>
    /// Cascas que entram e saem: duas chapas em série (ν = 0), presas nas duas pontas, com a força na linha do
    /// meio. É o caso dos dois tirantes em linha, com k = E·t·b/L: P/k; depois P2/(2k) a mais, com a chapa nova só
    /// com metade do acréscimo; e, ao sair a primeira, a segunda fica com P + P2 medido da posição em que entrou.
    /// </summary>
    [Fact]
    public void Cascas_que_entram_na_posicao_deformada()
    {
        const double e = 2e7, thickness = 0.01, width = 0.5, length = 1, p = 4000, p2 = 2000;
        var k = e * thickness * width / length;
        var mat = new Material("chapa", e, 0, e / 2);
        var model = new StructuralModel();
        var nodes = new Node[3, 2];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                nodes[i, j] = model.AddNode(10 * i + j + 1, i * length, j * width, 0);
                // Só a membrana trabalha: giros e deslocamento fora do plano presos; as pontas presas em tudo.
                model.AddSupport(new Support(nodes[i, j], new[] { i != 1, i != 1, true, true, true, true }));
            }
        }

        var a = model.AddShell(new ShellElement(1, nodes[0, 0], nodes[1, 0], nodes[1, 1], nodes[0, 1], thickness, mat));
        var b = model.AddShell(new ShellElement(2, nodes[1, 0], nodes[2, 0], nodes[2, 1], nodes[1, 1], thickness, mat));
        LoadCase Pull(double force) => new LoadCase("puxa").Add(new NodalLoad(nodes[1, 0], Fx: force / 2)).Add(new NodalLoad(nodes[1, 1], Fx: force / 2));

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("A") { Loads = Pull(p) },
            new ConstructionStage("entra B") { AddShells = new[] { b } },
            new ConstructionStage("P2") { Loads = Pull(p2) },
            new ConstructionStage("sai A") { RemoveShells = new[] { a } },
        }, stepsPerStage: 2);

        double Ux(int stage) => 0.5 * (stages[stage].Displacements[nodes[1, 0].Id].Ux + stages[stage].Displacements[nodes[1, 1].Id].Ux);
        double Right(int stage) => stages[stage].Reactions[nodes[2, 0].Id].Fx + stages[stage].Reactions[nodes[2, 1].Id].Fx;
        double Left(int stage) => stages[stage].Reactions[nodes[0, 0].Id].Fx + stages[stage].Reactions[nodes[0, 1].Id].Fx;
        _out.WriteLine($"cascas: u = {Ux(0):E6} ({p / k:E6}); {Ux(2):E6} ({(p + p2 / 2) / k:E6}); {Ux(3):E6} ({(2 * p + p2) / k:E6})");
        Near(p / k, Ux(0), relative: 1e-7);
        Near(-p, Left(0), relative: 1e-7);
        Near(p / k, Ux(1), relative: 1e-7);
        Near(0, Right(1), absolute: 1e-4);
        Near(0, stages[1].Shells[2].Nx, absolute: 1e-4);
        Near((p + p2 / 2) / k, Ux(2), relative: 1e-7);
        Near(-(p + p2 / 2), Left(2), relative: 1e-7);
        Near(-p2 / 2, Right(2), relative: 1e-7);
        Near((2 * p + p2) / k, Ux(3), relative: 1e-7);
        Near(-(p + p2), Right(3), relative: 1e-7);
        Near(0, Left(3), absolute: 1e-4);
    }

    /// <summary>
    /// Ações que não são forças, por etapa, nos dois tirantes em linha (k = EA/L). Etapa 1: só o de cima, com
    /// alongamento imposto δ: o nó desce δ sem esforço. Etapa 2: entra o de baixo e o de cima aquece ΔT: quer
    /// alongar a = α·ΔT·L e o de baixo se opõe; o nó desce a/2 e os dois ficam comprimidos de k·a/2. Etapa 3: o
    /// apoio de baixo sobe s: o nó sobe s/2 e a compressão cresce k·s/2.
    /// </summary>
    [Fact]
    public void Temperatura_alongamento_e_recalque_por_etapa()
    {
        const double length = 2.0, area = 1e-3, e = 2e8, alpha = 1.2e-5, delta = 0.05, heat = 400, settlement = 0.02;
        var k = e * area / length;
        var free = alpha * heat * length;
        var mat = new Material("aço", e, 0, 0, alpha);
        var sec = Section.Plane("tirante", area, 1e-8);
        var model = StructuralModel.Plane();
        var top = model.AddPlaneNode(1, 0, length);
        var mid = model.AddPlaneNode(2, 0, 0);
        var bottom = model.AddPlaneNode(3, 0, -length);
        var upper = model.AddMember(new Member(1, top, mid, sec, mat, MemberBehavior.Truss));
        var lower = model.AddMember(new Member(2, mid, bottom, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(top));
        model.AddSupport(Support.Pinned(bottom));
        model.AddSupport(Support.RollerX(mid));

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("alongamento") { Add = new[] { upper }, Loads = new LoadCase("δ").Add(new MemberElongation(upper, delta)) },
            new ConstructionStage("calor") { Add = new[] { lower }, Loads = new LoadCase("ΔT").Add(new MemberTemperatureLoad(upper, heat)) },
            new ConstructionStage("recalque") { Loads = new LoadCase("s").Add(new SupportDisplacement(bottom, Uz: settlement)) },
        });

        Near(-delta, stages[0].Displacements[2].Uz, relative: 1e-9);
        Near(0, stages[0].Members[1].Axial, absolute: 1e-6);
        Near(-delta - free / 2, stages[1].Displacements[2].Uz, relative: 1e-9);
        Near(-k * free / 2, stages[1].Members[1].Axial, relative: 1e-8);
        Near(-k * free / 2, stages[1].Members[2].Axial, relative: 1e-8);
        Near(-delta - free / 2 + settlement / 2, stages[2].Displacements[2].Uz, relative: 1e-9);
        Near(settlement, stages[2].Displacements[3].Uz, relative: 1e-12);
        Near(-k * (free + settlement) / 2, stages[2].Members[1].Axial, relative: 1e-8);
        Near(-k * (free + settlement) / 2, stages[2].Members[2].Axial, relative: 1e-8);
        Near(k * (free + settlement) / 2, stages[2].Reactions[3].Fz, relative: 1e-8);
    }

    /// <summary>
    /// Pressão seguidora aplicada numa etapa: faixa de cascas em balanço com pressão que acompanha a superfície. A
    /// análise em etapas (uma etapa só) tem de repetir a análise por passos de carga.
    /// </summary>
    [Fact]
    public void Pressao_seguidora_numa_etapa_repete_a_analise_por_passos()
    {
        const int elements = 8;
        const double length = 2.0, width = 0.2, thickness = 0.02, pressure = 40;
        var mat = new Material("chapa", 2e8, 0, 1e8);
        var model = new StructuralModel();
        var nodes = new Node[elements + 1, 2];
        for (var i = 0; i <= elements; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                nodes[i, j] = model.AddNode(10 * i + j + 1, length * i / elements, j * width, 0);
                if (i == 0)
                {
                    model.AddSupport(Support.Fixed(nodes[i, j]));
                }
            }
        }

        var lc = new LoadCase("p");
        for (var i = 0; i < elements; i++)
        {
            var shell = model.AddShell(new ShellElement(i + 1, nodes[i, 0], nodes[i + 1, 0], nodes[i + 1, 1], nodes[i, 1], thickness, mat));
            lc.Add(new ShellPressure(shell, pressure) { Follower = true });
        }

        var tip = nodes[elements, 0].Id;
        var byStep = LargeDisplacementAnalysis.Run(model, lc, steps: 8)[^1];
        var staged = LargeDisplacementAnalysis.RunStaged(model, new[] { new ConstructionStage("p") { Loads = lc } }, stepsPerStage: 8)[^1];
        _out.WriteLine($"pressão seguidora: ponta Ux = {staged.Displacements[tip].Ux:F5}, Uz = {staged.Displacements[tip].Uz:F5} (por passos {byStep.Displacements[tip].Ux:F5}, {byStep.Displacements[tip].Uz:F5})");
        Assert.True(Math.Abs(byStep.Displacements[tip].Uz) > 0.2 * length);
        Near(byStep.Displacements[tip].Uz, staged.Displacements[tip].Uz, relative: 1e-6);
        Near(byStep.Displacements[tip].Ux, staged.Displacements[tip].Ux, relative: 1e-6);
    }

    /// <summary>Coeficiente de fluência com envelhecimento: menor para carga aplicada mais tarde.</summary>
    private static double Phi(double t, double t0) => t <= t0 ? 0 : 3.0 / (1 + 0.2 * t0) * (1 - Math.Exp(-(t - t0) / 4));

    /// <summary>
    /// Fluência e retração na construção em etapas com grandes deslocamentos, no caso em que a geometria não muda:
    /// pilar misto (concreto e aço em paralelo) carregado em duas idades. Tem de dar a solução fechada do método
    /// passo a passo com o módulo efetivo ajustado pela idade, a mesma da análise linear em etapas (Ghali, Favre e
    /// Elbadry, Concrete Structures: Stresses and Deformations, 3ª ed., caps. 4 e 5, citado de memória): em cada
    /// intervalo, Δu = k_c'·d/(k_s + k_c'), com k_c' = k_c/(1 + χ·φ) e d a deformação imposta.
    /// </summary>
    [Fact]
    public void Fluencia_em_etapas_com_grandes_deslocamentos_pilar_misto()
    {
        const double height = 3, p1 = 2000, p2 = 800, t1 = 3, tEnd = 30, shrinkageEnd = -3e-4, chi = 0.8;
        double Shrinkage(double t) => shrinkageEnd * (1 - Math.Exp(-t / 10));
        var model = StructuralModel.Plane();
        var c1 = model.AddPlaneNode(1, 0, 0);
        var c2 = model.AddPlaneNode(2, 0, height);
        var concrete = model.AddMember(new Member(1, c1, c2, Section.Plane("concreto", 0.16, 1e-3), new Material("concreto", 30e6), MemberBehavior.Truss));
        var steel = model.AddMember(new Member(2, c1, c2, Section.Plane("aço", 8e-3, 1e-5), new Material("aço", 200e6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(c1));
        model.AddSupport(new Support(c2, new[] { true, false, false, false, false, false }));
        var states = LargeDisplacementAnalysis.RunStaged(
            model,
            new[]
            {
                new ConstructionStage("P1") { Add = new[] { concrete, steel }, Loads = new LoadCase("P1").Add(new NodalLoad(c2, Fz: -p1)) },
                new ConstructionStage("P2") { Time = t1, Loads = new LoadCase("P2").Add(new NodalLoad(c2, Fz: -p2)) },
            },
            stepsPerStage: 2,
            creep: new Dictionary<Member, TimeProperties> { [concrete] = new(Phi) { Shrinkage = Shrinkage } },
            aging: chi,
            finalTime: tEnd);

        double kc = 30e6 * 0.16 / height, ks = 200e6 * 8e-3 / height;
        var u0 = -p1 / (kc + ks);
        var k1 = kc / (1 + chi * Phi(t1, 0));
        var du1 = k1 * (Phi(t1, 0) * u0 + Shrinkage(t1) * height) / (ks + k1);
        var relaxed = -ks * du1;
        var ub = -p2 / (kc + ks);
        var k2 = kc / (1 + chi * Phi(tEnd, t1));
        var imposed = u0 * (Phi(tEnd, 0) - Phi(t1, 0))
            + relaxed / kc * (Phi(tEnd, t1 / 2) - Phi(t1, t1 / 2))
            + ub * Phi(tEnd, t1)
            + (Shrinkage(tEnd) - Shrinkage(t1)) * height;
        var du2 = k2 * imposed / (ks + k2);

        Assert.Equal(4, states.Count);
        Near(u0, states[0].Displacements[2].Uz, relative: 1e-8);
        Near(u0 + du1, states[1].Displacements[2].Uz, relative: 1e-8);
        Near(u0 + du1 + ub, states[2].Displacements[2].Uz, relative: 1e-8);
        Near(u0 + du1 + ub + du2, states[3].Displacements[2].Uz, relative: 1e-8);
        var steelForce = ks * (u0 + du1 + ub + du2);
        _out.WriteLine($"fluência em etapas (grandes deslocamentos): aço {states[3].Members[2].Axial:F1} ({steelForce:F1}); concreto {states[3].Members[1].Axial:F1} ({-p1 - p2 - steelForce:F1})");
        Near(steelForce, states[3].Members[2].Axial, relative: 1e-8);
        Near(-p1 - p2 - steelForce, states[3].Members[1].Axial, relative: 1e-8);
        Near(p1 + p2, states[3].Reactions[1].Fz, relative: 1e-8);
    }

    /// <summary>
    /// Fluência com mudança de geometria: treliça abatida de duas barras de concreto com a carga mantida. No fim do
    /// intervalo o esforço de cada barra é N_b = N_a + [EA/(1 + χ·φ)]·(Δ − φ·N_a·L0/EA)/L0, com Δ a variação do
    /// alongamento, e o equilíbrio é o da posição deformada, P = 2·N_b·(h + w)/L. A flecha cresce mais do que
    /// (1 + φ) vezes a elástica, porque a treliça fica mais abatida.
    /// </summary>
    [Fact]
    public void Fluencia_com_mudanca_de_geometria_na_trelica_abatida()
    {
        const double half = 2.0, rise = 0.3, e = 30e6, area = 0.01, chi = 0.8, tEnd = 2;
        var ea = e * area;
        var l0 = Math.Sqrt(half * half + rise * rise);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, -half, 0);
        var n2 = model.AddPlaneNode(2, 0, rise);
        var n3 = model.AddPlaneNode(3, half, 0);
        var mat = new Material("concreto", e);
        var sec = Section.Plane("barra", area, 1e-6);
        var left = model.AddMember(new Member(1, n1, n2, sec, mat, MemberBehavior.Truss));
        var right = model.AddMember(new Member(2, n2, n3, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));

        double Length(double w) => Math.Sqrt(half * half + (rise + w) * (rise + w));
        double Elastic(double w) => 2 * ea * (Length(w) - l0) / l0 * (rise + w) / Length(w);
        var first = -0.05 * rise;
        var p = Elastic(first);
        var phi = Phi(tEnd, 0);
        var before = ea * (Length(first) - l0) / l0;
        double After(double w) => before + ea / (1 + chi * phi) * (Length(w) - Length(first) - phi * before * l0 / ea) / l0;
        var second = Solve(w => 2 * After(w) * (rise + w) / Length(w) - p, first, -0.35 * rise);
        Near(p, 2 * After(second) * (rise + second) / Length(second), relative: 1e-10);

        var states = LargeDisplacementAnalysis.RunStaged(
            model,
            new[] { new ConstructionStage("P") { Add = new[] { left, right }, Loads = new LoadCase("P").Add(new NodalLoad(n2, Fz: p)) } },
            stepsPerStage: 4,
            creep: new Dictionary<Member, TimeProperties> { [left] = new(Phi), [right] = new(Phi) },
            aging: chi,
            finalTime: tEnd);

        _out.WriteLine($"treliça abatida com fluência: flecha {states[0].Displacements[2].Uz:F6} → {states[1].Displacements[2].Uz:F6} ({second:F6}); (1 + φ)·elástica = {(1 + phi) * first:F6}");
        Near(first, states[0].Displacements[2].Uz, relative: 1e-7);
        Near(second, states[1].Displacements[2].Uz, relative: 1e-7);
        Near(After(second), states[1].Members[1].Axial, relative: 1e-7);
        Assert.True(Math.Abs(second) > (1 + phi) * Math.Abs(first));
    }

    /// <summary>
    /// Fluência na flexão: balanço de concreto com força na ponta, no plano e no espaço (força nas duas direções).
    /// Numa estrutura isostática os esforços não mudam e a flecha cresce para (1 + φ) vezes a elástica (Ghali, Favre
    /// e Elbadry, cap. 4, citado de memória).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fluencia_na_flexao_de_um_balanco(bool space)
    {
        const double length = 4, e = 30e6, tEnd = 50;
        var mat = new Material("concreto", e, 0, e / 2.4);
        var sec = new Section("viga", 0.06, 4.5e-4, 2e-4, 3e-4);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddNode(i + 1, length * i / 4, 0, 0)).ToArray();
        var members = Enumerable.Range(0, 4).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat))).ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        const double scale = 0.01;
        var lc = new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -2 * scale, Fy: space ? scale : 0, Mx: space ? 0.5 * scale : 0));
        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("P") { Add = members, Loads = lc } }, stepsPerStage: 2,
            creep: members.ToDictionary(m => m, _ => new TimeProperties(Phi)), finalTime: tEnd);

        var phi = Phi(tEnd, 0);
        var tip = nodes[^1].Id;
        var elastic = -2 * scale * Math.Pow(length, 3) / (3 * e * sec.InertiaY);
        _out.WriteLine($"{(space ? "espaço" : "plano")}: flecha {states[0].Displacements[tip].Uz:E5} → {states[1].Displacements[tip].Uz:E5} ((1 + φ)·elástica = {(1 + phi) * elastic:E5})");
        Near(elastic, states[0].Displacements[tip].Uz, relative: 1e-4);
        Near((1 + phi) * states[0].Displacements[tip].Uz, states[1].Displacements[tip].Uz, relative: 1e-4);
        Near((1 + phi) * states[0].Displacements[tip].Ry, states[1].Displacements[tip].Ry, relative: 1e-4);
        Near(states[0].Members[1].MomentStart, states[1].Members[1].MomentStart, relative: 1e-5);
        if (space)
        {
            Near((1 + phi) * states[0].Displacements[tip].Uy, states[1].Displacements[tip].Uy, relative: 1e-4);
            Near((1 + phi) * states[0].Displacements[tip].Rx, states[1].Displacements[tip].Rx, relative: 1e-4);
        }
    }

    /// <summary>
    /// Sólido plástico que escoa dentro da construção em etapas (ν = 0, deformação de Green E e 2ª tensão de
    /// Piola-Kirchhoff S): o bloco A escoa com encruamento na etapa 1, S = (E + σy/H)/(1/E0 + 1/H); o bloco B, elástico,
    /// entra sem tensão na forma deformada; a carga seguinte é repartida entre os dois, com o A continuando a escoar;
    /// por fim o A sai. Força nominal de cada bloco: N = A0·λ·S.
    /// </summary>
    [Fact]
    public void Solido_plastico_que_escoa_dentro_das_etapas()
    {
        const double e = 1000, fy = 20, hardening = 100, side = 0.5, p = 8, p2 = 4;
        var area = side * side;
        var model = new StructuralModel();
        var mat = new Material("sólido", e, 0, e / 2);
        // Dois blocos separados, com as faces vizinhas presas uma à outra só na direção da força: o escoamento do
        // bloco A contrai a seção dele sem puxar o bloco B de lado.
        var blockA = SolidMesher.Box(model, new Vector3(0, 0, 0), new Vector3(1, side, side), 1, 1, 1, mat, SolidMeshType.Hexahedra);
        var blockB = SolidMesher.Box(model, new Vector3(1.5, 0, 0), new Vector3(1, side, side), 1, 1, 1, mat, SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes)
        {
            var end = n.X < 1e-9 || n.X > 2.5 - 1e-9;
            model.AddSupport(new Support(n, new[] { end, n.Y < 1e-9, n.Z < 1e-9, false, false, false }));
        }

        var first = blockA.Solids.ToArray();
        var second = blockB.Solids.ToArray();
        model.AddEqualConstraint(
            "interface", new[] { true, false, false, false, false, false },
            model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9 || Math.Abs(n.X - 1.5) < 1e-9).ToArray());
        LoadCase Pull(double force)
        {
            var lc = new LoadCase("puxa");
            foreach (var so in first)
            {
                for (var f = 0; f < so.Faces.Count; f++)
                {
                    if (so.Faces[f].All(i => Math.Abs(so.Nodes[i].X - 1) < 1e-9))
                    {
                        lc.Add(new SolidPressure(so, f, -force / area));
                    }
                }
            }

            return lc;
        }

        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("A") { Loads = Pull(p) },
            new ConstructionStage("entra B") { AddSolids = second },
            new ConstructionStage("P2") { Loads = Pull(p2) },
            new ConstructionStage("sai A") { RemoveSolids = first },
        }, stepsPerStage: 4, solidMaterials: first.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy, hardening)));

        // Bloco A em carga crescente: S(E) elastoplástico; bloco B: elástico, S = E0·E.
        double Plastic(double stretch)
        {
            var green = (stretch * stretch - 1) / 2;
            var stress = e * green <= fy ? e * green : (green + fy / hardening) / (1 / e + 1 / hardening);
            return area * stretch * stress;
        }

        double ElasticForce(double stretch) => area * stretch * e * (stretch * stretch - 1) / 2;
        var u1 = Solve(u => Plastic(1 + u) - p, 0, 0.5);
        var u3 = Solve(u => Plastic(1 + u) - ElasticForce((1 - u) / (1 - u1)) - (p + p2), u1, 0.5);
        var u4 = Solve(u => -ElasticForce((1 - u) / (1 - u1)) - (p + p2), u1, 1 - 0.6 * (1 - u1));
        var middle = model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).ToArray();
        double Ux(int stage) => middle.Average(n => stages[stage].Displacements[n.Id].Ux);
        _out.WriteLine($"sólido plástico em etapas: u = {Ux(0):F6} ({u1:F6}); {Ux(2):F6} ({u3:F6}); {Ux(3):F6} ({u4:F6})");
        Assert.True(p / area > 1.2 * fy);
        Near(u1, Ux(0), relative: 1e-6);
        Near(u1, Ux(1), relative: 1e-6);
        Near(u3, Ux(2), relative: 1e-6);
        Near(u4, Ux(3), relative: 1e-6);
        Near(-(p + p2), model.Nodes.Where(n => n.X > 2.5 - 1e-9).Sum(n => stages[3].Reactions[n.Id].Fx), relative: 1e-7);
    }

    /// <summary>
    /// Divisão automática das barras com fibras: um balanço elastoplástico modelado como uma barra só, dividida pela
    /// análise em oito trechos, tem de dar o mesmo que o modelo com oito barras; e uma viga com fibras que entra
    /// numa etapa, dividida em quatro, entra reta e sem esforço entre os nós já deslocados.
    /// </summary>
    [Fact]
    public void Barras_com_fibras_divididas_pela_analise()
    {
        const double e = 2e8, fy = 250e3, b = 0.1, h = 0.2, length = 2;
        var mat = new Material("aço", e, 0, e / 2.6);
        var sec = Section.Plane("retângulo", b * h, b * h * h * h / 12);
        var section = FiberSection.Rectangle(b, h, UniaxialMaterial.ElasticPlastic(e, fy, 0.02), 60);
        var load = 1.35 * fy * b * h * h / 6 / length;

        var one = StructuralModel.Plane();
        var a1 = one.AddPlaneNode(1, 0, 0);
        var a2 = one.AddPlaneNode(2, length, 0);
        var single = one.AddMember(new Member(1, a1, a2, sec, mat));
        one.AddSupport(Support.Fixed(a1));
        var whole = LargeDisplacementAnalysis.Run(
            one, new LoadCase("P").Add(new NodalLoad(a2, Fz: -load)), steps: 10,
            fibers: new Dictionary<Member, FiberSection> { [single] = section }, fiberDivisions: 8)[^1];

        var many = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, 9).Select(i => many.AddPlaneNode(i + 1, length * i / 8, 0)).ToArray();
        var members = Enumerable.Range(0, 8).Select(i => many.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat))).ToArray();
        many.AddSupport(Support.Fixed(nodes[0]));
        var split = LargeDisplacementAnalysis.Run(
            many, new LoadCase("P").Add(new NodalLoad(nodes[8], Fz: -load)), steps: 10,
            fibers: members.ToDictionary(m => m, _ => section), fiberDivisions: 1)[^1];

        _out.WriteLine($"barra dividida pela análise: flecha {whole.Displacements[2].Uz:E6} (oito barras {split.Displacements[9].Uz:E6}); momento no engaste {whole.Members[1].MomentStart:F3}");
        Near(split.Displacements[9].Uz, whole.Displacements[2].Uz, relative: 1e-8);
        Near(split.Displacements[9].Ux, whole.Displacements[2].Ux, relative: 1e-7);
        Near(load * (length + whole.Displacements[2].Ux), Math.Abs(whole.Members[1].MomentStart), relative: 1e-6);
        Near(0, whole.Members[1].MomentEnd, absolute: 1e-6 * load);

        // Viga com fibras (elásticas) que entra dividida numa etapa, entre nós já deslocados.
        var model = StructuralModel.Plane();
        var column = Enumerable.Range(0, 5).Select(i => model.AddPlaneNode(i + 1, 0, 3.0 * i / 4)).ToArray();
        var slender = new Section("perfil", 4e-3, 2e-6, 3e-6, 1e-6);
        var pieces = Enumerable.Range(0, 4).Select(i => model.AddMember(new Member(i + 1, column[i], column[i + 1], slender, mat))).ToArray();
        var far = model.AddPlaneNode(100, 4, 3);
        var beam = model.AddMember(new Member(100, column[4], far, sec, mat));
        model.AddSupport(Support.Fixed(column[0]));
        model.AddSupport(Support.Pinned(far));
        LoadCase Push() => new LoadCase("H").Add(new NodalLoad(column[4], Fx: 60));
        var stages = new[]
        {
            new ConstructionStage("pilar") { Add = pieces, Loads = Push() },
            new ConstructionStage("viga") { Add = new[] { beam } },
            new ConstructionStage("carga") { Loads = Push() },
        };
        var elasticFibers = new Dictionary<Member, FiberSection> { [beam] = FiberSection.Rectangle(b, h, UniaxialMaterial.Elastic(e), 400) };
        var withFibers = LargeDisplacementAnalysis.RunStaged(model, stages, stepsPerStage: 8, fibers: elasticFibers, fiberDivisions: 4);
        var plain = LargeDisplacementAnalysis.RunStaged(model, stages, stepsPerStage: 8);
        Assert.True(Math.Abs(withFibers[0].Displacements[5].Ry) > 0.3);
        Near(0, withFibers[1].Members[100].Axial, absolute: 1e-6);
        Near(0, withFibers[1].Members[100].MomentStart, absolute: 1e-6);
        Near(withFibers[0].Displacements[5].Ux, withFibers[1].Displacements[5].Ux, relative: 1e-9);
        Near(plain[2].Displacements[5].Ux, withFibers[2].Displacements[5].Ux, relative: 1e-4);
        Near(plain[2].Members[100].Axial, withFibers[2].Members[100].Axial, relative: 1e-3);
    }

    /// <summary>
    /// Fluência por fibra em barra de fibras, na construção em etapas com grandes deslocamentos. (1) Balanço com
    /// momento constante na ponta e fibras elásticas que fluem: a tensão não muda, e o giro da ponta cresce para
    /// (1 + φ)·M·L/EI. (2) Pilar misto (fibras de concreto que fluem e de aço que não fluem) com força axial: igual à
    /// análise linear em etapas com o intervalo bem dividido (as duas convergem para a solução contínua; o método
    /// das fibras é passo a passo com corretor do ponto médio; ver o teste seguinte).
    /// </summary>
    [Fact]
    public void Fluencia_por_fibra()
    {
        const double length = 3, b = 0.2, h = 0.4, ec = 30e6, tEnd = 30;
        var mat = new Material("concreto", ec, 0, ec / 2.4);
        var sec = Section.Plane("viga", b * h, b * h * h * h / 12);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var tip = model.AddPlaneNode(2, length, 0);
        var beam = model.AddMember(new Member(1, a, tip, sec, mat));
        model.AddSupport(Support.Fixed(a));
        const double moment = 2;
        var elasticCreeping = UniaxialMaterial.Elastic(ec) with { Creeps = true };
        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("M") { Add = new[] { beam }, Loads = new LoadCase("M").Add(new NodalLoad(tip, My: moment)) } },
            stepsPerStage: 1,
            fibers: new Dictionary<Member, FiberSection> { [beam] = FiberSection.Rectangle(b, h, elasticCreeping, 40) },
            creep: new Dictionary<Member, TimeProperties> { [beam] = new(Phi) }, finalTime: tEnd);
        var instant = moment * length / (ec * b * h * h * h / 12);
        _out.WriteLine($"fibras elásticas: giro {states[0].Displacements[2].Ry:E6} → {states[1].Displacements[2].Ry:E6} ((1 + φ)·{instant:E6})");
        Near(instant, Math.Abs(states[0].Displacements[2].Ry), relative: 1e-3);
        Near((1 + Phi(tEnd, 0)) * states[0].Displacements[2].Ry, states[1].Displacements[2].Ry, relative: 1e-6);

        // (2) Pilar misto.
        const double height = 3, p = 2000, t1 = 0, area = 0.16, steelArea = 8e-3;
        var column = StructuralModel.Plane();
        var c1 = column.AddPlaneNode(1, 0, 0);
        var c2 = column.AddPlaneNode(2, 0, height);
        var member = column.AddMember(new Member(1, c1, c2, Section.Plane("pilar", area + steelArea, 1e-3), mat));
        column.AddSupport(Support.Fixed(c1));
        column.AddSupport(new Support(c2, new[] { true, false, false, false, true, false }));
        var section = FiberSection.Rectangle(0.4, 0.4, UniaxialMaterial.NoTension(ec), 10)
            .With(new Fiber(0, steelArea, UniaxialMaterial.Elastic(200e6)));
        var fiberStates = LargeDisplacementAnalysis.RunStaged(
            column, new[] { new ConstructionStage("P") { Time = t1, Add = new[] { member }, Loads = new LoadCase("P").Add(new NodalLoad(c2, Fz: -p)) } },
            stepsPerStage: 1, fibers: new Dictionary<Member, FiberSection> { [member] = section }, fiberDivisions: 1,
            creep: new Dictionary<Member, TimeProperties> { [member] = new(Phi) }, finalTime: tEnd, creepIntervals: 240);

        var bars = StructuralModel.Plane();
        var d1 = bars.AddPlaneNode(1, 0, 0);
        var d2 = bars.AddPlaneNode(2, 0, height);
        var concreteBar = bars.AddMember(new Member(1, d1, d2, Section.Plane("concreto", area, 1e-3), new Material("concreto", ec), MemberBehavior.Truss));
        var steelBar = bars.AddMember(new Member(2, d1, d2, Section.Plane("aço", steelArea, 1e-5), new Material("aço", 200e6), MemberBehavior.Truss));
        bars.AddSupport(Support.Pinned(d1));
        bars.AddSupport(new Support(d2, new[] { true, false, false, false, false, false }));
        var linear = StagedConstructionAnalysis.RunWithCreep(
            bars, new[] { new ConstructionStage("P") { Time = t1, Add = new[] { concreteBar, steelBar }, Loads = new LoadCase("P").Add(new NodalLoad(d2, Fz: -p)) } },
            new Dictionary<Member, TimeProperties> { [concreteBar] = new(Phi) }, tEnd, intervals: 60);
        _out.WriteLine($"pilar misto de fibras: {fiberStates[0].Displacements[2].Uz:E6} → {fiberStates[1].Displacements[2].Uz:E6} (linear em etapas {linear[^1].State.Displacement(2).Uz:E6})");
        Near(linear[0].State.Displacement(2).Uz, fiberStates[0].Displacements[2].Uz, relative: 1e-6);
        Near(linear[^1].State.Displacement(2).Uz, fiberStates[1].Displacements[2].Uz, relative: 2e-3);
    }

    /// <summary>
    /// Ordem de convergência da fluência por fibra com o corretor do ponto médio: pilar misto do teste anterior contra
    /// a análise linear em etapas com 960 intervalos (χ = 0,5). Sem o corretor o método era de 1ª ordem (0,6% com 60
    /// intervalos); com ele o erro cai cerca de quatro vezes quando o número de intervalos dobra e fica abaixo de 0,03%
    /// com 24.
    /// </summary>
    [Fact]
    public void Fluencia_por_fibra_converge_em_segunda_ordem()
    {
        const double height = 3, p = 2000, t1 = 0, area = 0.16, steelArea = 8e-3, ec = 30e6, tEnd = 30;
        var mat = new Material("concreto", ec, 0, ec / 2.4);
        var bars = StructuralModel.Plane();
        var d1 = bars.AddPlaneNode(1, 0, 0);
        var d2 = bars.AddPlaneNode(2, 0, height);
        var concreteBar = bars.AddMember(new Member(1, d1, d2, Section.Plane("concreto", area, 1e-3), new Material("concreto", ec), MemberBehavior.Truss));
        var steelBar = bars.AddMember(new Member(2, d1, d2, Section.Plane("aço", steelArea, 1e-5), new Material("aço", 200e6), MemberBehavior.Truss));
        bars.AddSupport(Support.Pinned(d1));
        bars.AddSupport(new Support(d2, new[] { true, false, false, false, false, false }));
        var reference = StagedConstructionAnalysis.RunWithCreep(
            bars, new[] { new ConstructionStage("P") { Time = t1, Add = new[] { concreteBar, steelBar }, Loads = new LoadCase("P").Add(new NodalLoad(d2, Fz: -p)) } },
            new Dictionary<Member, TimeProperties> { [concreteBar] = new(Phi) }, tEnd, intervals: 960)[^1].State.Displacement(2).Uz;
        var errors = new Dictionary<int, double>();
        foreach (var n in new[] { 12, 24, 48 })
        {
            var column = StructuralModel.Plane();
            var c1 = column.AddPlaneNode(1, 0, 0);
            var c2 = column.AddPlaneNode(2, 0, height);
            var member = column.AddMember(new Member(1, c1, c2, Section.Plane("pilar", area + steelArea, 1e-3), mat));
            column.AddSupport(Support.Fixed(c1));
            column.AddSupport(new Support(c2, new[] { true, false, false, false, true, false }));
            var section = FiberSection.Rectangle(0.4, 0.4, UniaxialMaterial.NoTension(ec), 10).With(new Fiber(0, steelArea, UniaxialMaterial.Elastic(200e6)));
            var st = LargeDisplacementAnalysis.RunStaged(
                column, new[] { new ConstructionStage("P") { Time = t1, Add = new[] { member }, Loads = new LoadCase("P").Add(new NodalLoad(c2, Fz: -p)) } },
                stepsPerStage: 1, fibers: new Dictionary<Member, FiberSection> { [member] = section }, fiberDivisions: 1,
                creep: new Dictionary<Member, TimeProperties> { [member] = new(Phi) }, finalTime: tEnd, creepIntervals: n);
            errors[n] = Math.Abs((st[1].Displacements[2].Uz - reference) / reference);
            _out.WriteLine($"{n} intervalos: erro {errors[n]:E3}");
        }

        Assert.True(errors[24] < 3e-4);
        Assert.True(errors[12] / errors[48] > 8, "Ordem de convergência abaixo de 1,5.");
    }

    /// <summary>
    /// Fluência com fissuração: balanço de concreto armado com momento constante, concreto sem resistência à tração
    /// e aço que não flui, fluência sem envelhecimento φ(t, τ) = φ∞·(1 − e^(−(t − τ)/T)). Muito tempo depois, a
    /// resposta é a do módulo efetivo E/(1 + φ∞) (teorema do valor final da viscoelasticidade linear): seção no
    /// estádio II com n' = Es·(1 + φ∞)/Ec, κ = M/(E'·I_II) (Ghali, Favre e Elbadry, cap. 7, citado de memória). A
    /// linha neutra desce e a tensão no concreto cai.
    /// </summary>
    [Fact]
    public void Fluencia_com_fissuracao_em_secao_de_concreto_armado()
    {
        const double length = 2, b = 0.5, h = 0.12, d = 0.095, steel = 5e-4, ec = 25e6, es = 210e6, moment = 6, infinity = 2.5, tau = 1;
        double Creep(double t, double t0) => t <= t0 ? 0 : infinity * (1 - Math.Exp(-(t - t0) / tau));
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var tip = model.AddPlaneNode(2, length, 0);
        var beam = model.AddMember(new Member(1, a, tip, Section.Plane("laje", b * h, b * h * h * h / 12), new Material("concreto", ec, 0, ec / 2.4)));
        model.AddSupport(Support.Fixed(a));
        // Momento que traciona a face de baixo: aço a d da face de cima.
        var section = FiberSection.Rectangle(b, h, UniaxialMaterial.NoTension(ec), 120)
            .With(new Fiber(h / 2 - d, steel, UniaxialMaterial.Elastic(es)));
        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("M") { Add = new[] { beam }, Loads = new LoadCase("M").Add(new NodalLoad(tip, My: -moment)) } },
            stepsPerStage: 4, fibers: new Dictionary<Member, FiberSection> { [beam] = section },
            creep: new Dictionary<Member, TimeProperties> { [beam] = new(Creep) }, finalTime: 40 * tau, creepIntervals: 40);

        double Curvature(double n, double modulus)
        {
            var x = (-n * steel + Math.Sqrt(n * n * steel * steel + 2 * n * steel * b * d)) / b;
            var inertia = b * x * x * x / 3 + n * steel * (d - x) * (d - x);
            return moment / (modulus * inertia);
        }

        var shortTerm = Curvature(es / ec, ec) * length;
        var longTerm = Curvature(es * (1 + infinity) / ec, ec / (1 + infinity)) * length;
        var r0 = Math.Abs(states[0].Displacements[2].Ry);
        var r1 = Math.Abs(states[1].Displacements[2].Ry);
        _out.WriteLine($"fissurada com fluência: giro {r0:E5} (estádio II {shortTerm:E5}) → {r1:E5} (módulo efetivo {longTerm:E5}; sem fissuração seria {(1 + infinity) * shortTerm:E5})");
        Near(shortTerm, r0, relative: 2e-3);
        Near(longTerm, r1, relative: 1e-2);
        Assert.True(r1 < 0.97 * (1 + infinity) * r0);
    }

    /// <summary>
    /// Fluência de cascas com grandes deslocamentos: faixa de casca em balanço com momento na ponta que dá giro de
    /// 0,8 rad, fluência sem envelhecimento φ(t, τ) = φ∞·(1 − e^(−(t − τ)/T)) com φ∞ = 2. O momento é o mesmo em
    /// todas as seções em qualquer deformada (isostática), então a curvatura cresce para (1 + φ)·M/(E·I) e a faixa
    /// continua um arco de círculo: giro θ = (1 + φ)·M·L/(E·I), Ux = L·sen θ/θ − L, Uz = L·(1 − cos θ)/θ. Numa segunda
    /// faixa livre, a retração ε_sh encurta a faixa em ε_sh·L sem esforços. O mesmo com a casca em camadas que fluem
    /// (fluência por camada, sobre a deformação elástica de cada uma).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fluencia_e_retracao_de_cascas_com_grandes_deslocamentos(bool layered)
    {
        const double e = 30e6, t = 0.1, width = 0.4, length = 4, infinity = 2, tau = 10, tEnd = 200;
        double Creep(double time, double t0) => time <= t0 ? 0 : infinity * (1 - Math.Exp(-(time - t0) / tau));
        var inertia = width * t * t * t / 12;
        var moment = 0.8 * e * inertia / length;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, new Vector3(0, 0, 0), new Vector3(length, 0, 0), new Vector3(length, width, 0), new Vector3(0, width, 0),
            16, 1, new PanelProperties(t, new Material("concreto", e, 0, e / 2)));
        foreach (var n in mesh.Nodes)
        {
            var root = n.X < 1e-9;
            var anchor = root && n.Y < 1e-9;
            model.AddSupport(new Support(n, new[] { root, anchor, root, anchor, root, anchor }));
        }

        var tip = mesh.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("M");
        foreach (var n in tip)
        {
            lc.Add(new NodalLoad(n, My: moment / tip.Length));
        }

        // Com camadas: 200 camadas elásticas que fluem (a inércia integrada pelo ponto médio fica 1/(4·200²) abaixo).
        var layers = layered
            ? mesh.Shells.ToDictionary(sh => sh, _ => LayeredSection.Uniform(t, LayerMaterial.Elastic(e, 0) with { Creeps = true }, 200))
            : null;
        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("M") { Loads = lc } }, stepsPerStage: 4,
            shellCreep: mesh.Shells.ToDictionary(sh => sh, _ => new TimeProperties(Creep)), finalTime: tEnd, creepIntervals: 12,
            layeredSections: layers);
        var theta0 = moment * length / (e * inertia) / (layered ? 1 - 1.0 / (4 * 200 * 200) : 1);
        var theta = (1 + Creep(tEnd, 0)) * theta0;
        var end = states[^1].Displacements[tip[0].Id];
        var ux = length * Math.Sin(theta) / theta - length;
        var uz = length * (1 - Math.Cos(theta)) / theta;
        _out.WriteLine($"cascas com fluência: giro {states[0].Displacements[tip[0].Id].Ry:F5} → {end.Ry:F5} ((1 + φ)·{theta0:F4} = {theta:F5}); Ux {end.Ux:F5} ({ux:F5}); Uz {end.Uz:F5} (±{uz:F5})");
        Near(theta0, Math.Abs(states[0].Displacements[tip[0].Id].Ry), relative: 2e-3);
        Near(theta, Math.Abs(end.Ry), relative: 2e-3);
        Near(ux, end.Ux, relative: 5e-3);
        Near(uz, Math.Abs(end.Uz), relative: 5e-3);

        if (layered)
        {
            return;
        }

        // Retração de uma faixa livre (só apoios isostáticos): encurta sem esforços.
        const double shrinkage = -4e-4;
        var free = new StructuralModel();
        var strip = PanelMesher.Quadrilateral(free, new Vector3(0, 0, 0), new Vector3(length, 0, 0), new Vector3(length, width, 0), new Vector3(0, width, 0),
            8, 1, new PanelProperties(t, new Material("concreto", e, 0, e / 2)));
        foreach (var n in strip.Nodes)
        {
            var root = n.X < 1e-9;
            var anchor = root && n.Y < 1e-9;
            free.AddSupport(new Support(n, new[] { root, anchor, true, anchor, root, anchor }));
        }

        var shrunk = LargeDisplacementAnalysis.RunStaged(
            free, new[] { new ConstructionStage("peso nulo") }, stepsPerStage: 1,
            shellCreep: strip.Shells.ToDictionary(sh => sh, _ => new TimeProperties(Creep) { Shrinkage = time => shrinkage * time / tEnd }), finalTime: tEnd);
        var far = strip.Nodes.First(n => Math.Abs(n.X - length) < 1e-9);
        _out.WriteLine($"retração: Ux da ponta {shrunk[^1].Displacements[far.Id].Ux:E5} (ε·L = {shrinkage * length:E5}); Nx {shrunk[^1].Shells[strip.Shells[0].Id].Nx:E3}");
        Near(shrinkage * length, shrunk[^1].Displacements[far.Id].Ux, relative: 1e-6);
        Near(0, shrunk[^1].Shells[strip.Shells[0].Id].Nx, absolute: 1e-6);
    }

    /// <summary>
    /// Fluência e retração de sólidos com grandes deslocamentos (por ponto de integração, sobre a deformação de Green):
    /// bloco de 4 × 0,4 × 0,4 m apoiado sem restringir a contração lateral e comprimido por força constante na face
    /// livre. A tensão não muda (isostático), então o encurtamento cresce para (1 + φ) vezes o elástico; com retração
    /// ε_sh, soma ε_sh·L, e a tensão continua F/A.
    /// </summary>
    [Fact]
    public void Fluencia_e_retracao_de_solidos_com_grandes_deslocamentos()
    {
        const double e = 30e6, side = 0.4, length = 4, force = 800, infinity = 2.2, tau = 15, tEnd = 300, shrinkage = -3e-4;
        double Creep(double time, double t0) => time <= t0 ? 0 : infinity * (1 - Math.Exp(-(time - t0) / tau));
        var model = new StructuralModel();
        SolidMesher.Box(model, new Vector3(0, 0, 0), new Vector3(length, side, side), 4, 1, 1, new Material("concreto", e, 0, e / 2), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9))
        {
            model.AddSupport(new Support(n, new[] { true, n.Y < 1e-9, n.Z < 1e-9, false, false, false }));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("P");
        foreach (var n in face)
        {
            lc.Add(new NodalLoad(n, Fx: -force / face.Length));
        }

        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("P") { Loads = lc } }, stepsPerStage: 2,
            solidCreep: model.Solids.ToDictionary(so => so, _ => new TimeProperties(Creep) { Shrinkage = time => shrinkage * time / tEnd }),
            finalTime: tEnd, creepIntervals: 12);
        var elastic = -force * length / (e * side * side);
        var expected = (1 + Creep(tEnd, 0)) * elastic + shrinkage * length;
        var end = states[^1].Displacements[face[0].Id].Ux;
        var stress = states[^1].Solids[model.Solids.First().Id].Sx;
        _out.WriteLine($"sólidos: encurtamento {states[0].Displacements[face[0].Id].Ux:E5} → {end:E5} ((1 + φ)·elástico + ε_sh·L = {expected:E5}); σx {stress:F2} (F/A = {-force / (side * side):F2})");
        Near(elastic, states[0].Displacements[face[0].Id].Ux, relative: 1e-3);
        Near(expected, end, relative: 2e-3);
        Near(-force / (side * side), stress, relative: 2e-3);
    }

    /// <summary>
    /// Casca em camadas com fluência e redistribuição: placa de concreto (camadas que fluem, E = 30 GPa) com uma camada
    /// de aço (não flui, 200 GPa) comprimida no plano por força constante. O aço passa a levar mais carga com o tempo;
    /// o encurtamento confere com a análise linear em etapas de duas barras em paralelo com as mesmas áreas (960
    /// intervalos, χ = 0,5), a mesma referência do pilar misto por fibras.
    /// </summary>
    [Fact]
    public void Fluencia_de_casca_em_camadas_com_aco_redistribui()
    {
        const double length = 2, width = 0.4, t = 0.2, steelThickness = 0.004, ec = 30e6, es = 200e6, p = 1500, tEnd = 30;
        var bars = StructuralModel.Plane();
        var d1 = bars.AddPlaneNode(1, 0, 0);
        var d2 = bars.AddPlaneNode(2, length, 0);
        var concreteBar = bars.AddMember(new Member(1, d1, d2, Section.Plane("concreto", width * t, 1e-3), new Material("concreto", ec), MemberBehavior.Truss));
        var steelBar = bars.AddMember(new Member(2, d1, d2, Section.Plane("aço", width * steelThickness, 1e-5), new Material("aço", es), MemberBehavior.Truss));
        bars.AddSupport(Support.Pinned(d1));
        bars.AddSupport(new Support(d2, new[] { false, false, true, false, false, false }));
        var reference = StagedConstructionAnalysis.RunWithCreep(
            bars, new[] { new ConstructionStage("P") { Add = new[] { concreteBar, steelBar }, Loads = new LoadCase("P").Add(new NodalLoad(d2, Fx: -p)) } },
            new Dictionary<Member, TimeProperties> { [concreteBar] = new(Phi) }, tEnd, intervals: 960)[^1].State.Displacement(2).Ux;

        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, new Vector3(0, 0, 0), new Vector3(length, 0, 0), new Vector3(length, width, 0), new Vector3(0, width, 0),
            4, 1, new PanelProperties(t, new Material("concreto", ec, 0, ec / 2)));
        foreach (var n in mesh.Nodes)
        {
            var root = n.X < 1e-9;
            var anchor = root && n.Y < 1e-9;
            model.AddSupport(new Support(n, new[] { root, anchor, true, true, true, anchor }));
        }

        var tip = mesh.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("P");
        foreach (var n in tip)
        {
            lc.Add(new NodalLoad(n, Fx: -p / tip.Length));
        }

        var section = LayeredSection.Uniform(t, LayerMaterial.Elastic(ec, 0) with { Creeps = true }, 10)
            .With(new ShellLayer(0, steelThickness, LayerMaterial.Elastic(es, 0)));
        var states = LargeDisplacementAnalysis.RunStaged(
            model, new[] { new ConstructionStage("P") { Loads = lc } }, stepsPerStage: 1,
            shellCreep: mesh.Shells.ToDictionary(sh => sh, _ => new TimeProperties(Phi)), finalTime: tEnd, creepIntervals: 48,
            layeredSections: mesh.Shells.ToDictionary(sh => sh, _ => section));
        var start = states[0].Displacements[tip[0].Id].Ux;
        var end = states[^1].Displacements[tip[0].Id].Ux;
        var elastic = -p * length / (ec * width * t + es * width * steelThickness);
        _out.WriteLine($"camadas com aço: encurtamento {start:E5} (elástico {elastic:E5}) → {end:E5} (duas barras {reference:E5})");
        Near(elastic, start, relative: 1e-6);
        Near(reference, end, relative: 1e-3);
    }
}
