using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Modo de flambagem: fator que multiplica o carregamento e forma do modo (maior translação = 1).</summary>
public sealed record BucklingMode(int Number, double Factor, IReadOnlyDictionary<int, NodeDisplacement> Shape);

/// <summary>Resultado da análise de flambagem linear.</summary>
public sealed record BucklingResult(string LoadCaseName, IReadOnlyList<BucklingMode> Modes, IReadOnlyList<string> Notes);

/// <summary>
/// Flambagem linear (carga crítica de Euler da estrutura): acha os fatores λ para os quais (K + λ·Kg)·φ = 0, com Kg
/// a rigidez geométrica dos esforços normais do caso de carga em análise linear. A carga crítica é λ vezes o
/// carregamento. Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed.,
/// seção 14.5 (eqs. 14.5-2 a 14.5-5); Timoshenko e Gere, Theory of Elastic Stability.
/// </summary>
/// <remarks>
/// Só o esforço normal das barras entra na rigidez geométrica (flambagem por flexão; não cobre a flambagem lateral
/// com torção). É a flambagem clássica: ignora as deformações anteriores à flambagem e as imperfeições, por isso a
/// carga calculada é um limite superior e não substitui a verificação da norma. Discretize as barras comprimidas em
/// duas ou mais para a carga crítica convergir.
/// </remarks>
public static class BucklingAnalysis
{
    /// <summary>Calcula os primeiros modos de flambagem (fatores positivos, em ordem crescente).</summary>
    public static BucklingResult Run(StructuralModel model, LoadCase loadCase, int modes = 1)
    {
        if (modes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(modes));
        }

        var linear = LinearStaticAnalysis.RunOnce(model, loadCase, new LinearStaticAnalysis.SolveOptions(), out _);
        var axial = PDeltaAnalysis.AxialForces(model, linear);
        LinearStaticAnalysis.RunOnce(
            model,
            loadCase,
            new LinearStaticAnalysis.SolveOptions { AxialForces = axial, SeparateGeometric = true },
            out var snapshot);

        var notes = linear.Notes.ToList();
        var result = new List<BucklingMode>();
        var kg = snapshot.ReducedExtra;
        var n = snapshot.Independent.Length;
        if (kg is null || n == 0)
        {
            notes.Add("Nenhuma barra tem esforço normal neste caso de carga: não há flambagem a calcular.");
            return new BucklingResult(loadCase.Name, result, notes);
        }

        var negative = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                negative[i, j] = -kg[i, j];
            }
        }

        var chol = Cholesky.TryFactor(snapshot.ReducedStiffness, out _)
            ?? throw new InvalidOperationException("A matriz de rigidez não é positiva definida.");
        var (values, vectors) = GeneralizedEigen.Solve(chol, negative);
        var threshold = 1e-12 * Math.Max(Math.Abs(values[0]), Math.Abs(values[^1]));
        for (var e = 0; e < n && result.Count < modes; e++)
        {
            if (values[e] <= threshold)
            {
                break;
            }

            result.Add(new BucklingMode(result.Count + 1, 1.0 / values[e], Normalized(snapshot, vectors[e])));
        }

        if (result.Count == 0)
        {
            notes.Add("Nenhum fator de flambagem positivo: o carregamento não comprime a estrutura de modo a flambá-la.");
        }

        return new BucklingResult(loadCase.Name, result, notes);
    }

    /// <summary>Forma do modo com a maior translação igual a 1.</summary>
    private static IReadOnlyDictionary<int, NodeDisplacement> Normalized(
        LinearStaticAnalysis.Snapshot snapshot, double[] vector)
    {
        var largest = 0.0;
        var signed = 0.0;
        foreach (var d in snapshot.Expand(vector).Values)
        {
            foreach (var v in new[] { d.Ux, d.Uy, d.Uz })
            {
                if (Math.Abs(v) > largest * (1 + 1e-9))
                {
                    largest = Math.Abs(v);
                    signed = v;
                }
            }
        }

        return snapshot.Expand(vector, signed != 0 ? 1.0 / signed : 1.0);
    }
}
