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
}
