using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Ponto de partida do P-Delta por cargas fictícias (<see cref="PDeltaPredictor"/>) e conferência de estabilidade comum às
/// combinações (<see cref="StabilityBound"/>): o resultado é o da análise de cada combinação sozinha, e a combinação acima
/// da carga crítica continua acusada.
/// </summary>
public class PDeltaPredictorTests
{
    /// <summary>Dois pavimentos com laje de casca, viga rotulada carregada no vão e diafragma no topo.</summary>
    private static (StructuralModel Model, LoadCase[] Cases) Building()
    {
        var model = new StructuralModel();
        var concrete = new Material("concreto", 30e6, 25, 12.5e6);
        var id = 0;
        var m = 0;
        var corners = new[] { (0, 0), (2, 0), (0, 2), (2, 2) };
        var below = corners.Select(c => model.AddNode(++id, 3.0 * c.Item1, 3.0 * c.Item2, 0)).ToArray();
        foreach (var b in below)
        {
            model.AddSupport(Support.Fixed(b));
        }

        var cases = new[] { "G", "Vx", "Vy" }.Select(n => model.AddLoadCase(new LoadCase(n))).ToArray();
        var shell = 0;
        for (var floor = 1; floor <= 2; floor++)
        {
            var top = new Node[3, 3];
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++)
                    top[i, j] = model.AddNode(++id, 3.0 * i, 3.0 * j, 3.5 * floor);
            for (var c = 0; c < 4; c++)
            {
                var t = top[corners[c].Item1, corners[c].Item2];
                model.AddMember(Frame3(++m, below[c], t));
                below[c] = t;
            }

            var pinned = model.AddMember(new Member(++m, top[0, 0], top[0, 1], SpaceSection, Steel3D) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
            cases[0].Add(new MemberDistributedLoad(pinned, LoadDirection.GlobalZ, -12, -12));
            for (var i = 0; i < 2 && floor == 1; i++)
                for (var j = 0; j < 2; j++)
                    model.AddShell(new ShellElement(++shell, top[i, j], top[i + 1, j], top[i + 1, j + 1], top[i, j + 1], 0.15, concrete));
            if (floor == 2)
            {
                foreach (var (a, b) in new[] { (top[0, 1], top[0, 2]), (top[0, 0], top[1, 0]), (top[1, 0], top[2, 0]), (top[2, 0], top[2, 1]), (top[2, 1], top[2, 2]),
                    (top[0, 2], top[1, 2]), (top[1, 2], top[2, 2]), (top[1, 0], top[1, 1]), (top[1, 1], top[1, 2]) })
                {
                    model.AddMember(Frame3(++m, a, b));
                }

                model.AddDiaphragm("Topo", [.. top.Cast<Node>()]);
            }

            foreach (var n in top)
            {
                cases[0].Add(new NodalLoad(n, Fz: -120));
                cases[1].Add(new NodalLoad(n, Fx: 4));
                cases[2].Add(new NodalLoad(n, Fy: 3));
            }
        }

        return (model, cases);
    }

    [Fact]
    public void Combinacao_prevista_da_o_resultado_da_analise_sozinha_ja_na_primeira_iteracao()
    {
        var (model, cases) = Building();
        var factors = new LinearStaticAnalysis.FactorCache();
        var solved = cases.Select(c => LinearStaticAnalysis.Run(model, c, factors)).ToArray();
        foreach (var f in new[] { new[] { 1.4, 1.4, 0 }, [1.4, 0, 1.4], [1.0, -1.4, 0.6], [1.35, 0, 0] })
        {
            var combination = LoadCase.FromCombination(new LoadCombination("ELU", [.. cases.Zip(f)]));
            var direct = PDeltaAnalysis.Run(model, combination, tolerance: 1e-10);
            var predicted = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-7, 50, factors, [.. solved.Zip(f)]);
            Assert.Contains("1 iteração(ões)", predicted.Diagnostics.Single(d => d.Code == "PDELTA_NAO_SOMAVEL").Message);
            foreach (var n in model.Nodes)
            {
                var (a, b) = (direct.Displacement(n.Id), predicted.Displacement(n.Id));
                Near(a.Ux, b.Ux, relative: 1e-6, absolute: 1e-10);
                Near(a.Uy, b.Uy, relative: 1e-6, absolute: 1e-10);
                Near(a.Uz, b.Uz, relative: 1e-6, absolute: 1e-10);
            }

            foreach (var member in model.Members)
            {
                var (a, b) = (direct.InternalForcesAt(member.Id, member.Length / 2), predicted.InternalForcesAt(member.Id, member.Length / 2));
                Near(a.N, b.N, relative: 1e-6, absolute: 1e-5);
                Near(a.My, b.My, relative: 1e-6, absolute: 1e-5);
                Near(a.Mz, b.Mz, relative: 1e-6, absolute: 1e-5);
            }
        }
    }

    [Fact]
    public void Combinacao_acima_da_carga_critica_continua_acusada_depois_de_uma_estavel()
    {
        var (model, cases) = Building();
        var factors = new LinearStaticAnalysis.FactorCache();
        var solved = cases.Select(c => LinearStaticAnalysis.Run(model, c, factors)).ToArray();
        AnalysisResult Solve(double g) => PDeltaAnalysis.Run(model, LoadCase.FromCombination(new LoadCombination("ELU", [(cases[0], g), (cases[1], 1.0)])),
            CancellationToken.None, null, 1e-7, 50, factors, [(solved[0], g), (solved[1], 1.0)]);
        Solve(1.0);
        var error = Assert.Throws<InvalidOperationException>(() => Solve(1e4));
        Assert.Contains("perdeu a rigidez", error.Message);
    }

    [Fact]
    public void Envoltoria_estavel_cobre_a_combinacao_e_nao_cobre_a_que_passa_da_critica()
    {
        var (model, cases) = Building();
        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, cases[0], factors);
        var data = LinearStaticAnalysis.Check(model, cases[0], factors);
        var bound = new StabilityBound(model);
        // A mesma compressão em todas as barras, sem membrana: a pequena é estável e cobre a tração; a enorme não é.
        bool Covers(double n) => bound.Covers(cases[0], data, factors, factors.Latest!, model.Members.ToDictionary(m => m.Id, _ => n),
            model.Shells.ToDictionary(s => s.Id, _ => (0.0, 0.0, 0.0)), model.Shells.ToDictionary(s => s.Id, _ => new ShellForces[4].Select(_ => new ShellForces(0, 0, 0, 0, 0, 0, 0, 0, 0)).ToArray()));
        Assert.True(Covers(-10));
        Assert.True(Covers(50));
        Assert.False(Covers(-1e9));
        Assert.True(Covers(-12)); // dentro da folga da primeira envoltória, sem conferir de novo
    }
}
