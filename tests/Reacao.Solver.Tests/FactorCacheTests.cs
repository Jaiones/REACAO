using Reacao.Core.Model;
using Reacao.Solver.Linear;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

public class FactorCacheTests
{
    /// <summary>Combinações em paralelo que pedem a mesma matriz: uma fatora, as outras esperam e leem a dela.</summary>
    [Fact]
    public void Same_matrix_asked_in_parallel_is_factored_once()
    {
        var cache = new LinearStaticAnalysis.FactorCache();
        var made = 0;
        SparseMatrix Matrix(double diagonal) => SparseMatrix.FromDense(new[,] { { diagonal, 1 }, { 1, diagonal } });
        Cholesky? Ask(double diagonal)
        {
            var a = Matrix(diagonal);
            return cache.GetOrFactor(a, () =>
            {
                Interlocked.Increment(ref made);
                Thread.Sleep(20); // as outras chegam com a conta no meio
                return Cholesky.TryFactor(a, out _);
            });
        }

        Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => Assert.NotNull(Ask(i % 2 == 0 ? 4 : 5)));

        Assert.Equal(2, made);
        Assert.Equal(2, cache.Factored);
        // Sem solução não se guarda nada: quem pedir de novo tenta de novo.
        Assert.Null(Ask(0.5));
        Assert.Null(Ask(0.5));
        Assert.Equal(4, made);
    }

    /// <summary>
    /// Pórtico com X só de tração: a rigidez guardada pelo conjunto de tirantes frouxos dá os mesmos números da análise sozinha,
    /// algarismo por algarismo, nas reações e nos esforços, e não serve depois que uma barra do modelo muda.
    /// </summary>
    [Fact]
    public void Stiffness_kept_by_slack_ties_gives_the_result_of_the_analysis_alone()
    {
        var model = new StructuralModel();
        var n = new[] { (0.0, 0.0), (0, 4), (6, 4), (6, 0) }.Select((p, i) => model.AddNode(i + 1, p.Item1, 0, p.Item2)).ToArray();
        model.AddMember(Frame3(1, n[0], n[1]));
        model.AddMember(Frame3(2, n[1], n[2]));
        model.AddMember(Frame3(3, n[3], n[2]));
        model.AddMember(new Member(4, n[0], n[2], SpaceSection, Steel3D, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n[3], n[1], SpaceSection, Steel3D, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[3]));
        var right = new LoadCase("Direita").Add(new NodalLoad(n[1], Fx: 30, Fz: -5));
        var left = new LoadCase("Esquerda").Add(new NodalLoad(n[1], Fx: -20, Fz: -5));
        var settling = new LoadCase("Recalque").Add(new SupportDisplacement(n[3], Uz: -0.002));
        var cache = new LinearStaticAnalysis.FactorCache();

        foreach (var load in new[] { right, left, right, settling, left })
            Same(load);
        var hits = cache.Hits;
        Same(right);
        Assert.True(cache.Hits > hits);

        var before = LinearStaticAnalysis.Run(model, right, cache).Displacement(2).Ux;
        model.ReplaceMember(model.GetMember(1).WithModifiers(new StiffnessModifiers { BendingY = 0.01, BendingZ = 0.01, Axial = 0.01 }));
        Same(right);
        Assert.NotEqual(before, LinearStaticAnalysis.Run(model, right, cache).Displacement(2).Ux);

        void Same(LoadCase load)
        {
            var (alone, shared) = (LinearStaticAnalysis.Run(model, load), LinearStaticAnalysis.Run(model, load, cache));
            Assert.Single(alone.Diagnostics, d => d.Code == "BARRAS_DESLIGADAS");
            Assert.Equal(alone.Diagnostics.Select(d => d.Message), shared.Diagnostics.Select(d => d.Message));
            foreach (var node in n)
                Assert.Equal(alone.Displacement(node.Id), shared.Displacement(node.Id));
            Assert.Equal(alone.Reaction(1), shared.Reaction(1));
            Assert.Equal(alone.Reaction(4), shared.Reaction(4));
            foreach (var m in model.Members)
                Assert.Equal(alone.InternalForcesAt(m.Id, m.Length / 2), shared.InternalForcesAt(m.Id, m.Length / 2));
        }
    }
}
