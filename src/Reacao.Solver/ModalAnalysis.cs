using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Opções da análise modal.</summary>
public sealed record ModalOptions
{
    /// <summary>Formulação da massa das barras (massa específica do material × área).</summary>
    public MassFormulation Mass { get; init; } = MassFormulation.Consistent;

    /// <summary>Massas concentradas nos nós, além da massa das barras.</summary>
    public IReadOnlyList<NodalMass> NodalMasses { get; init; } = Array.Empty<NodalMass>();

    /// <summary>
    /// Caso de carga cujo esforço normal (análise P-Delta) entra na rigidez: tração aumenta as frequências e
    /// compressão as reduz. Nulo = rigidez da estrutura descarregada.
    /// </summary>
    public LoadCase? StiffnessCase { get; init; }
}

/// <summary>
/// Modo de vibração. A forma é normalizada pela massa (φᵀ·M·φ = 1).
/// </summary>
public sealed record VibrationMode(
    int Number,
    double Eigenvalue,
    double AngularFrequency,
    double Frequency,
    double Period,
    IReadOnlyDictionary<int, NodeDisplacement> Shape);

/// <summary>Resultado da análise modal.</summary>
public sealed record ModalResult(IReadOnlyList<VibrationMode> Modes, double TotalMass, IReadOnlyList<string> Notes);

/// <summary>
/// Análise modal (vibração livre sem amortecimento): K·φ = ω²·M·φ. Devolve os modos em ordem crescente de frequência.
/// A unidade de massa é a consistente com o modelo (força·tempo²/comprimento): em kN e m, tonelada.
/// Referências: Logan, A First Course in the Finite Element Method, 4ª ed., seções 16.2, 16.4 e 16.6; Cook, Malkus
/// e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., seções 13.3 (massa), 13.5 (frequências e
/// modos) e 13.7 (condensação de Guyan, usada nas barras com liberações).
/// </summary>
public static class ModalAnalysis
{
    /// <summary>Calcula os primeiros modos de vibração.</summary>
    public static ModalResult Run(StructuralModel model, int modes, ModalOptions? options = null)
    {
        if (modes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(modes));
        }

        options ??= new ModalOptions();
        IReadOnlyDictionary<int, double>? axial = null;
        var notes = new List<string>();
        if (options.StiffnessCase is not null)
        {
            PDeltaAnalysis.Solve(model, options.StiffnessCase, 1e-9, out axial);
            notes.Add($"Rigidez com o esforço normal do caso \"{options.StiffnessCase.Name}\" (P-Delta).");
        }

        LinearStaticAnalysis.RunOnce(
            model,
            new LoadCase("modal"),
            new LinearStaticAnalysis.SolveOptions
            {
                AxialForces = axial,
                Mass = options.Mass,
                NodalMasses = options.NodalMasses,
            },
            out var snapshot);

        var mass = snapshot.ReducedExtra!;
        if (snapshot.TotalMass <= 0)
        {
            throw new InvalidOperationException(
                "O modelo não tem massa: informe a massa específica dos materiais ou massas nos nós.");
        }

        var chol = Cholesky.TryFactor(snapshot.ReducedStiffness, out _)
            ?? throw new InvalidOperationException("A matriz de rigidez não é positiva definida.");
        var (values, vectors) = GeneralizedEigen.Solve(chol, mass);
        var threshold = 1e-13 * values[0];
        var result = new List<VibrationMode>();
        for (var e = 0; e < values.Length && result.Count < modes; e++)
        {
            if (values[e] <= threshold)
            {
                break;
            }

            // φᵀ·K·φ = 1 e φᵀ·M·φ = μ: divide por √μ para normalizar pela massa.
            var eigenvalue = 1.0 / values[e];
            var omega = Math.Sqrt(eigenvalue);
            var shape = snapshot.Expand(vectors[e], 1.0 / Math.Sqrt(values[e]));
            result.Add(new VibrationMode(
                result.Count + 1, eigenvalue, omega, omega / (2 * Math.PI), 2 * Math.PI / omega, shape));
        }

        if (result.Count < modes)
        {
            notes.Add($"O modelo só tem {result.Count} modo(s) com massa.");
        }

        return new ModalResult(result, snapshot.TotalMass, notes);
    }
}
