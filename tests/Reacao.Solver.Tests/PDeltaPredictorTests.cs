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
        var below0 = below[0];
        foreach (var b in below)
        {
            // Uma base sobre molas e outra com recalque: a reação de 2ª ordem sai pela mola e pela rigidez.
            model.AddSupport(b == below[1] ? new Support(b, [true, true, false, true, true, true], [0, 0, 5e4, 0, 0, 0]) : Support.Fixed(b));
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
                    model.AddShell(new ShellElement(++shell, top[i, j], top[i + 1, j], top[i + 1, j + 1], top[i, j + 1], 0.15, concrete)
                    {
                        Modifiers = i == 0 ? new ShellModifiers { Topping = true } : null, // capa sobre nervuras: 2ª ordem só no plano
                    });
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

        cases[0].Add(new SupportDisplacement(below0, Uz: -0.004));
        return (model, cases);
    }

    [Fact]
    public void Combinacao_prevista_da_o_resultado_da_analise_sozinha_sem_montar_a_rigidez_de_novo()
    {
        var (model, cases) = Building();
        var factors = new LinearStaticAnalysis.FactorCache();
        var solved = cases.Select(c => LinearStaticAnalysis.Run(model, c, factors)).ToArray();
        var all = new[] { new[] { 1.4, 1.4, 0 }, [1.4, 0, 1.4], [1.0, -1.4, 0.6], [1.35, 0, 0] };
        // Avisadas antes, as combinações cabem numa conferência de estabilidade só.
        factors.ExpectCombinations(model, [.. all.Select(f => (IReadOnlyList<(AnalysisResult, double)>)[.. solved.Zip(f)])]);
        foreach (var f in all)
        {
            var combination = LoadCase.FromCombination(new LoadCombination("ELU", [.. cases.Zip(f)]));
            var direct = PDeltaAnalysis.Run(model, combination, tolerance: 1e-10);
            var predicted = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-9, 50, factors, [.. solved.Zip(f)]);
            // Tirado do equilíbrio: os esforços das cascas ficam por calcular até alguém pedir.
            Assert.IsType<ComputedRows<ShellForces>>(predicted.ShellResults);
            Assert.Single(predicted.Diagnostics, d => d.Code == "PDELTA_NAO_SOMAVEL");
            Assert.True(predicted.Equilibrium.IsSatisfied());
            Assert.Equal(1, factors.Factored);
            foreach (var support in model.Supports)
            {
                var (a, b) = (direct.Reaction(support.Node.Id), predicted.Reaction(support.Node.Id));
                foreach (var (x, y) in new[] { (a.Fx, b.Fx), (a.Fy, b.Fy), (a.Fz, b.Fz), (a.Mx, b.Mx), (a.My, b.My), (a.Mz, b.Mz) })
                {
                    Near(x, y, relative: 1e-6, absolute: 1e-5);
                }
            }

            foreach (var shell in model.Shells)
            {
                Forces(direct.Shell(shell.Id), predicted.Shell(shell.Id));
                Forces(direct.ShellAtNode(shell.Id, 2), predicted.ShellAtNode(shell.Id, 2));
                // Forças da casca nos nós: a parte de 2ª ordem sai de u menos a soma dos casos (não há vetor guardado).
                foreach (var (x, y) in direct.ShellNodeForces[shell.Id].Zip(predicted.ShellNodeForces[shell.Id]))
                {
                    Near(x, y, relative: 1e-6, absolute: 1e-5);
                }
            }

            var cut = model.Shells.First();
            var (whole, part) = (direct.SectionCut(cut.Nodes.Take(2), [cut], model.Members.Take(2)), predicted.SectionCut(cut.Nodes.Take(2), [cut], model.Members.Take(2)));
            Near(whole.Fz, part.Fz, relative: 1e-6, absolute: 1e-5);
            Near(whole.Mx, part.Mx, relative: 1e-6, absolute: 1e-5);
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

        var predictor = factors.Predictor(model, cases[0], LinearStaticAnalysis.Check(model, cases[0], factors), factors.Latest!);
        Assert.Equal(1, predictor!.Stability.Confirmations);
    }

    private static void Forces(ShellForces a, ShellForces b)
    {
        foreach (var (x, y) in new[] { (a.Nx, b.Nx), (a.Ny, b.Ny), (a.Nxy, b.Nxy), (a.Mx, b.Mx), (a.My, b.My), (a.Mxy, b.Mxy), (a.Qx, b.Qx), (a.Qy, b.Qy) })
        {
            Near(x, y, relative: 1e-6, absolute: 1e-5);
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
        Assert.Equal(2, bound.Confirmations);
    }

    [Fact]
    public void Combinacoes_avisadas_entram_na_primeira_envoltoria_e_a_instavel_nao_atrapalha()
    {
        var (model, cases) = Building();
        var factors = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.Run(model, cases[0], factors);
        var data = LinearStaticAnalysis.Check(model, cases[0], factors);
        double[] Lowest(double n) => [.. model.Members.Select(_ => n), .. model.Shells.Select(_ => 0.0)];
        bool Covers(StabilityBound bound, double n) => bound.Covers(cases[0], data, factors, factors.Latest!, Lowest(n));

        // Sem aviso, -40 fica fora da envoltória de -10 (o dobro mais a folga) e pede outra fatoração; avisada, não.
        var alone = new StabilityBound(model);
        Assert.True(Covers(alone, -10));
        Assert.True(Covers(alone, -40));
        Assert.Equal(2, alone.Confirmations);
        var told = new StabilityBound(model);
        told.Expect(Lowest(-40));
        Assert.True(Covers(told, -10));
        Assert.True(Covers(told, -40));
        Assert.Equal(1, told.Confirmations);

        // A envoltória avisada que passa da crítica custa uma tentativa e sai: a combinação segue com a dela.
        var unstable = new StabilityBound(model);
        unstable.Expect(Lowest(-1e9));
        Assert.True(Covers(unstable, -10));
        Assert.True(Covers(unstable, -40));
        Assert.Equal(3, unstable.Confirmations);
    }
}
