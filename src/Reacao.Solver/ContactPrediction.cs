using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Que barras de contato (treliças que só trabalham à compressão) se abrem sob uma carga, com uma fatoração só: a de todas
/// encostadas. Tirar a barra i de rigidez k é somar o par de forças λ = k·e nas pontas dela (fórmula de Woodbury), então
/// os alongamentos saem de e = e₀ + F·λ, com F a flexibilidade entre os contatos, sem refazer a matriz da malha a cada
/// conjunto. É uma previsão: quem usa confirma com a análise do modelo sem as barras abertas.
/// </summary>
public sealed class ContactPrediction
{
    private const int MaxPasses = 50;

    // Acima disso a previsão não compensa: F tem barras² termos e cada barra pede uma solução completa (15 mil molas numa base
    // do galpão de 2 naves eram 1,8 GB e 4 min); quem usa segue pelo conjunto ativo, que confirma com a análise de qualquer jeito.
    internal const int MaxBars = 3000;

    private readonly IReadOnlyList<Member> _bars;
    private readonly double[] _stiffness;
    private readonly double[,] _flexibility;

    private ContactPrediction(IReadOnlyList<Member> bars, double[,] flexibility)
    {
        _bars = bars;
        _flexibility = flexibility;
        _stiffness = [.. bars.Select(b => b.Material.ElasticModulus * b.Section.Area / b.Length)];
    }

    /// <summary>Prepara a previsão no modelo com todas as barras encostadas; nulo se a fatoração dele não está em <paramref name="factors"/> ou com mais de <see cref="MaxBars"/> barras.</summary>
    /// <param name="loadCase">Qualquer caso já resolvido neste modelo com as mesmas <paramref name="factors"/>.</param>
    public static ContactPrediction? Of(StructuralModel closed, LoadCase loadCase, IReadOnlyList<Member> bars, LinearStaticAnalysis.FactorCache factors)
    {
        if (bars.Count > MaxBars)
        {
            return null;
        }

        LinearStaticAnalysis.RunOnce(closed, loadCase, new LinearStaticAnalysis.SolveOptions { Factors = factors, AssembleOnly = true }, out var snapshot);
        if (factors.Find(snapshot.Stiffness) is not { } factor)
        {
            return null;
        }

        var position = snapshot.Free.Select((dof, i) => (dof, i)).ToDictionary(x => x.dof, x => x.i);
        // Cada barra é um vetor esparso b (as translações das duas pontas) e F[i, j] = bᵢᵀ·K⁻¹·bⱼ: uma solução por barra e
        // o produto com as poucas posições de bⱼ. Guardar L⁻¹·bᵢ de todas (barras × graus de liberdade) estourava a memória
        // na base do galpão de 2 naves, com as malhas de várias bases em paralelo.
        var sparse = new Dictionary<int, double>[bars.Count];
        for (var i = 0; i < bars.Count; i++)
        {
            var b = sparse[i] = [];
            var (x, y, z) = Axis(bars[i]);
            Span<double> axis = [x, y, z];
            for (var d = 0; d < 3; d++)
            {
                Add(bars[i].Start, d, -axis[d]);
                Add(bars[i].End, d, axis[d]);
            }

            void Add(Node node, int direction, double value)
            {
                if (!position.TryGetValue(LinearStaticAnalysis.DofPerNode * snapshot.IndexOf(node.Id) + direction, out var free))
                {
                    return;
                }

                if (snapshot.Transform is null)
                {
                    b[free] = b.GetValueOrDefault(free) + value;
                    return;
                }

                foreach (var (q, coefficient) in snapshot.Transform[free])
                {
                    b[q] = b.GetValueOrDefault(q) + value * coefficient;
                }
            }
        }

        var flexibility = new double[bars.Count, bars.Count];
        var (dense, solution, work) = (new double[factor.Size], new double[factor.Size], new double[factor.Size]);
        for (var i = 0; i < bars.Count; i++)
        {
            foreach (var (q, v) in sparse[i])
            {
                dense[q] = v;
            }

            factor.Solve(dense, solution, work);
            foreach (var q in sparse[i].Keys)
            {
                dense[q] = 0;
            }

            for (var j = 0; j <= i; j++)
            {
                var f = 0.0;
                foreach (var (q, v) in sparse[j])
                {
                    f += v * solution[q];
                }

                flexibility[i, j] = flexibility[j, i] = f;
            }
        }

        return new ContactPrediction(bars, flexibility);
    }

    /// <summary>As barras que se abrem, a partir do resultado com todas encostadas; nulo se o conjunto não se acerta.</summary>
    public IReadOnlyCollection<int>? Open(AnalysisResult closed)
    {
        var n = _bars.Count;
        var initial = _bars.Select(b => Elongation(closed, b)).ToArray();
        var elongation = (double[])initial.Clone();
        var open = new bool[n];
        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var changed = false;
            for (var i = 0; i < n; i++)
            {
                var opens = open[i] ? elongation[i] >= 0 : elongation[i] > 0;
                changed |= opens != open[i];
                open[i] = opens;
            }

            if (!changed)
            {
                return [.. Enumerable.Range(0, n).Where(i => open[i]).Select(i => _bars[i].Id)];
            }

            // (1/k − F)·λ = e₀ nas abertas.
            var set = Enumerable.Range(0, n).Where(i => open[i]).ToArray();
            var a = new double[set.Length, set.Length];
            var force = new double[set.Length];
            for (var i = 0; i < set.Length; i++)
            {
                force[i] = initial[set[i]];
                for (var j = 0; j < set.Length; j++)
                {
                    a[i, j] = (i == j ? 1 / _stiffness[set[i]] : 0) - _flexibility[set[i], set[j]];
                }
            }

            // Não definida positiva: sem estas barras a malha vira mecanismo.
            if (set.Length > 0)
            {
                if (Cholesky.TryFactor(a, out _) is not { } factor)
                {
                    return null;
                }

                force = factor.Solve(force);
            }

            for (var i = 0; i < n; i++)
            {
                elongation[i] = initial[i];
                for (var j = 0; j < set.Length; j++)
                {
                    elongation[i] += _flexibility[i, set[j]] * force[j];
                }
            }
        }

        return null;
    }

    private static (double X, double Y, double Z) Axis(Member bar) =>
        ((bar.End.X - bar.Start.X) / bar.Length, (bar.End.Y - bar.Start.Y) / bar.Length, (bar.End.Z - bar.Start.Z) / bar.Length);

    private static double Elongation(AnalysisResult result, Member bar)
    {
        var (x, y, z) = Axis(bar);
        var (a, b) = (result.Displacement(bar.Start.Id), result.Displacement(bar.End.Id));
        return (b.Ux - a.Ux) * x + (b.Uy - a.Uy) * y + (b.Uz - a.Uz) * z;
    }
}
