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
        var mat = new Material("aço", e, 0.3);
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
        var mat = new Material("aço", 2e8, 0.3, 7.7e7);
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
}
