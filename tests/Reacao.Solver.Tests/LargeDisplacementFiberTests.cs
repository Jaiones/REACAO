using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Seções de fibras dentro da análise de grandes deslocamentos (barra corrotacional com material não linear), por
/// passos de carga, por comprimento de arco e na construção em etapas.
/// </summary>
public class LargeDisplacementFiberTests
{
    private const double E = 2e8, Fy = 250e3;
    private readonly ITestOutputHelper _out;

    public LargeDisplacementFiberTests(ITestOutputHelper output) => _out = output;

    private static (StructuralModel Model, Node[] Nodes, Member[] Members) Cantilever(bool space, double length, int elements, Section sec, bool vertical = false)
    {
        var mat = new Material("aço", E, 0, E / 2.6);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1)
            .Select(i => vertical ? model.AddNode(i + 1, 0, 0, length * i / elements) : model.AddNode(i + 1, length * i / elements, 0, 0)).ToArray();
        var members = Enumerable.Range(0, elements).Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat))).ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        return (model, nodes, members);
    }

    /// <summary>
    /// Com deslocamentos pequenos, a barra corrotacional com fibras tem de repetir a análise de fibras de pequenos
    /// deslocamentos (mesma malha, mesma seção): seção assimétrica (retângulo elastoplástico com uma barra a mais
    /// numa face) já escoada, com a carga nos dois sentidos e, no espaço, em flexão oblíqua. Confere a convenção de
    /// sinais das curvaturas no plano e no espaço.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, -1)]
    [InlineData(true, 1)]
    [InlineData(true, -1)]
    public void Deslocamentos_pequenos_repetem_a_analise_de_fibras(bool space, int sense)
    {
        const double b = 0.2, h = 0.4, length = 1.2;
        var steel = UniaxialMaterial.ElasticPlastic(E, Fy, 0.01);
        var section = FiberSection.Rectangle(b, h, steel, 40, space ? 12 : 1).With(new Fiber(-0.17, 2e-3, steel) { Y = space ? 0.05 : 0 });
        var sec = new Section("retângulo", b * h, b * h * h * h / 12, h * b * b * b / 12, 1e-3);
        var (model, nodes, members) = Cantilever(space, length, 8, sec);
        var my = Fy * b * h * h / 6;
        var lc = new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: sense * 1.5 * my / length, Fy: space ? 0.25 * my / length : 0, Fx: 20));
        var sections = members.ToDictionary(m => m, _ => section);

        var small = FiberFrameAnalysis.Run(model, lc, sections, new FiberFrameOptions { Divisions = 1, Steps = 20 })[^1];
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 20, fibers: sections, fiberDivisions: 1)[^1];

        var tip = nodes[^1].Id;
        _out.WriteLine($"{(space ? "espaço" : "plano")} {sense:+0;-0}: Uz {large.Displacements[tip].Uz:E5} ({small.Displacements[tip].Uz:E5}); Uy {large.Displacements[tip].Uy:E4} ({small.Displacements[tip].Uy:E4}); Ux {large.Displacements[tip].Ux:E4} ({small.Displacements[tip].Ux:E4})");
        var elasticSection = FiberSection.Rectangle(b, h, UniaxialMaterial.Elastic(E), 40, space ? 12 : 1).With(new Fiber(-0.17, 2e-3, UniaxialMaterial.Elastic(E)) { Y = space ? 0.05 : 0 });
        var elastic = FiberFrameAnalysis.Run(model, lc, members.ToDictionary(m => m, _ => elasticSection), new FiberFrameOptions { Divisions = 1, Steps = 1 })[^1];
        _out.WriteLine($"  flecha / flecha elástica = {small.Displacements[tip].Uz / elastic.Displacements[tip].Uz:F3}");
        Assert.True(Math.Abs(small.Displacements[tip].Uz) > 1.1 * Math.Abs(elastic.Displacements[tip].Uz));
        Near(small.Displacements[tip].Uz, large.Displacements[tip].Uz, relative: 2e-3);
        Near(small.Displacements[tip].Ry, large.Displacements[tip].Ry, relative: 2e-3);
        if (space)
        {
            Near(small.Displacements[tip].Uy, large.Displacements[tip].Uy, relative: 3e-3);
        }
    }

    /// <summary>
    /// Flexão pura elastoplástica com grandes rotações, e descarga, na construção em etapas. Seção retangular com
    /// patamar: com M = 1,35·My a curvatura é κ = κy/√(3 − 2·M/My) (Hibbeler, Resistência dos Materiais, 7ª ed.,
    /// seção 6.10) e a barra vira um arco de círculo: giro κ·L, ponta em (sen(κL)/κ; (1 − cos κL)/κ). Retirado o
    /// momento, a descarga é elástica e fica a curvatura κ − M/EI. Entre as duas etapas entra uma escora, sem
    /// esforço, na ponta já deslocada, e ela sai antes da descarga.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Flexao_pura_elastoplastica_com_grandes_rotacoes_e_descarga_em_etapas(bool space)
    {
        const double b = 0.05, h = 0.02, length = 4, ratio = 1.35;
        var inertia = b * h * h * h / 12;
        var my = Fy * b * h * h / 6;
        var yieldCurvature = 2 * Fy / (E * h);
        var curvature = yieldCurvature / Math.Sqrt(3 - 2 * ratio);
        var residual = curvature - ratio * yieldCurvature;
        var section = FiberSection.Rectangle(b, h, UniaxialMaterial.ElasticPlastic(E, Fy), 400);
        var sec = new Section("lâmina", b * h, inertia, h * b * b * b / 12, 1e-7);
        var (model, nodes, members) = Cantilever(space, length, 32, sec);
        var tip = nodes[^1];
        var ground = model.AddNode(100, length, 0, -1);
        model.AddSupport(Support.Pinned(ground));
        var strut = model.AddMember(new Member(100, tip, ground, sec, new Material("aço", E, 0, E / 2.6), MemberBehavior.Truss));

        // My positivo gira de Z para X: a ponta desce.
        var stages = LargeDisplacementAnalysis.RunStaged(model, new[]
        {
            new ConstructionStage("momento") { Add = members, Loads = new LoadCase("M").Add(new NodalLoad(tip, My: ratio * my)) },
            new ConstructionStage("escora") { Add = new[] { strut } },
            new ConstructionStage("descarga") { Remove = new[] { strut }, Loads = new LoadCase("−M").Add(new NodalLoad(tip, My: -ratio * my)) },
        }, stepsPerStage: 20, tolerance: 1e-7, fibers: members.ToDictionary(m => m, _ => section), fiberDivisions: 1);

        var theta = curvature * length;
        var d = stages[0].Displacements[tip.Id];
        _out.WriteLine($"{(space ? "espaço" : "plano")}: giro {d.Ry:F5} (κL = {theta:F5}); Ux {d.Ux:F5} ({Math.Sin(theta) / curvature - length:F5}); Uz {d.Uz:F5} ({-(1 - Math.Cos(theta)) / curvature:F5})");
        Assert.True(theta > 0.9);
        Near(theta, d.Ry, relative: 2e-4);
        Near(Math.Sin(theta) / curvature - length, d.Ux, relative: 1e-3);
        Near(-(1 - Math.Cos(theta)) / curvature, d.Uz, relative: 1e-3);
        Near(ratio * my, Math.Abs(stages[0].Members[1].MomentStart), relative: 1e-6);

        // A escora entra sem esforço e nada se move.
        Near(0, stages[1].Members[100].Axial, absolute: 1e-6);
        Near(d.Uz, stages[1].Displacements[tip.Id].Uz, relative: 1e-8);

        var back = residual * length;
        var r = stages[2].Displacements[tip.Id];
        _out.WriteLine($"  depois da descarga: giro {r.Ry:F5} ({back:F5}); Uz {r.Uz:F5} ({-(1 - Math.Cos(back)) / residual:F5})");
        Near(back, r.Ry, relative: 5e-4);
        Near(-(1 - Math.Cos(back)) / residual, r.Uz, relative: 2e-3);
        Near(0, stages[2].Members[1].MomentStart, absolute: 1e-6 * my);
    }

    /// <summary>
    /// Pilar em balanço elastoplástico com compressão P e força lateral H, levado além da carga máxima pelo
    /// comprimento de arco. No ramo descendente o pilar gira em torno da rótula da base (ângulo φ da corda) e o
    /// equilíbrio na posição deformada dá H·L·cos φ + P·L·sen φ = Mp·(1 − n²), com n = N/Ny e N = P·cos φ − H·sen φ
    /// na base (interação da seção retangular: Hibbeler, Resistência dos Materiais, 7ª ed., cap. 8; Neal, The
    /// Plastic Methods of Structural Analysis, cap. 5, citado de memória). A carga máxima fica abaixo de
    /// Mp·(1 − n²)/L, que é o colapso sem o efeito da posição deformada.
    /// </summary>
    [Fact]
    public void Pilar_elastoplastico_alem_da_carga_maxima_por_comprimento_de_arco()
    {
        const double b = 0.2, h = 0.2, length = 3;
        var mp = Fy * b * h * h / 4;
        var squash = Fy * b * h;
        var p = 0.2 * squash;
        var section = FiberSection.Rectangle(b, h, UniaxialMaterial.ElasticPlastic(E, Fy), 100);
        var sec = new Section("pilar", b * h, b * h * h * h / 12, b * h * h * h / 12, 1e-3);
        var (model, nodes, members) = Cantilever(false, length, 24, sec, vertical: true);
        var top = nodes[^1];
        var reference = mp * (1 - 0.04) / length;
        var lc = new LoadCase("P + H").Add(new NodalLoad(top, Fz: -p, Fx: reference));
        // P e H crescem juntos, com o mesmo fator.
        var fibers = members.ToDictionary(m => m, _ => section);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var path = LargeDisplacementAnalysis.RunArcLength(
            model, lc, new ArcLengthOptions { InitialLoadFactor = 0.1, MaxSteps = 3000, MaxLoadFactor = 2, Stop = s => s.Displacements[top.Id].Ux > 0.45 }, fibers: fibers, fiberDivisions: 1);
        watch.Stop();

        var peak = path.MaxBy(s => s.LoadFactor)!;
        var last = path[^1];
        _out.WriteLine($"{path.Count} passos em {watch.ElapsedMilliseconds} ms; fator máximo {peak.LoadFactor:F4} com Ux = {peak.Displacements[top.Id].Ux:F4}; último {last.LoadFactor:F4} com Ux = {last.Displacements[top.Id].Ux:F4}");
        Assert.True(peak.LoadFactor < 1 && peak.LoadFactor > 0.7);
        Assert.True(last.LoadFactor < 0.9 * peak.LoadFactor);
        Assert.True(last.Displacements[top.Id].Ux > 0.45);

        // Ramo descendente: equilíbrio do pilar girado em torno da rótula da base, com a carga (λ·P, λ·H) do passo.
        foreach (var step in path.Where(s => s.Displacements[top.Id].Ux > 0.25))
        {
            var d = step.Displacements[top.Id];
            double x = d.Ux, z = length + d.Uz;
            double fx = step.LoadFactor * reference, fz = step.LoadFactor * p;
            var chord = Math.Sqrt(x * x + z * z);
            var axial = (fz * z - fx * x) / chord;
            var capacity = mp * (1 - Math.Pow(axial / squash, 2));
            Near(capacity, fx * z + fz * x, relative: 0.03);
        }
    }
}
