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

    private readonly IReadOnlyList<Member> _bars;
    private readonly double[] _stiffness;
    private readonly double[,] _flexibility;

    private ContactPrediction(IReadOnlyList<Member> bars, double[,] flexibility)
    {
        _bars = bars;
        _flexibility = flexibility;
        _stiffness = [.. bars.Select(b => b.Material.ElasticModulus * b.Section.Area / b.Length)];
    }

    /// <summary>Prepara a previsão no modelo com todas as barras encostadas; nulo se a fatoração dele não está em <paramref name="factors"/>.</summary>
    /// <param name="loadCase">Qualquer caso já resolvido neste modelo com as mesmas <paramref name="factors"/>.</param>
    public static ContactPrediction? Of(StructuralModel closed, LoadCase loadCase, IReadOnlyList<Member> bars, LinearStaticAnalysis.FactorCache factors)
    {
        LinearStaticAnalysis.RunOnce(closed, loadCase, new LinearStaticAnalysis.SolveOptions { Factors = factors, AssembleOnly = true }, out var snapshot);
        if (factors.Find(snapshot.Stiffness) is not { } factor)
        {
            return null;
        }

        var position = snapshot.Free.Select((dof, i) => (dof, i)).ToDictionary(x => x.dof, x => x.i);
        var columns = new double[bars.Count][];
        for (var i = 0; i < bars.Count; i++)
        {
            var b = new double[factor.Size];
            var (x, y, z) = Axis(bars[i]);
            Span<double> axis = [x, y, z];
            for (var d = 0; d < 3; d++)
            {
                Add(bars[i].Start, d, -axis[d]);
                Add(bars[i].End, d, axis[d]);
            }

            factor.ForwardSolve(b, columns[i] = new double[factor.Size]);

            void Add(Node node, int direction, double value)
            {
                if (!position.TryGetValue(LinearStaticAnalysis.DofPerNode * snapshot.IndexOf(node.Id) + direction, out var free))
                {
                    return;
                }

                if (snapshot.Transform is null)
                {
                    b[free] += value;
                    return;
                }

                foreach (var (q, coefficient) in snapshot.Transform[free])
                {
                    b[q] += value * coefficient;
                }
            }
        }

        var flexibility = new double[bars.Count, bars.Count];
        for (var i = 0; i < bars.Count; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                flexibility[i, j] = flexibility[j, i] = Cholesky.Dot(columns[i], columns[j]);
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
