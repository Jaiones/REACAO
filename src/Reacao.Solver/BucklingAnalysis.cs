using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Modo de flambagem: fator que multiplica o carregamento e forma do modo (maior translação = 1).</summary>
public sealed record BucklingMode(int Number, double Factor, IReadOnlyDictionary<int, NodeDisplacement> Shape);

/// <summary>Resultado da análise de flambagem linear.</summary>
public sealed record BucklingResult(string LoadCaseName, IReadOnlyList<BucklingMode> Modes, IReadOnlyList<string> Notes)
{
    private readonly IReadOnlyList<Diagnostic>? _diagnostics;

    /// <summary>
    /// Observações com código, argumentos e elementos; sem lista própria, cada texto de <see cref="Notes"/> vira um
    /// diagnóstico de código <c>NOTA</c>.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics
    {
        get => _diagnostics ?? Notes.Select(n => new Diagnostic("NOTA", n)).ToArray();
        init => _diagnostics = value;
    }
}

/// <summary>
/// Flambagem linear (carga crítica de Euler da estrutura): acha os fatores λ para os quais (K + λ·Kg)·φ = 0, com Kg
/// a rigidez geométrica dos esforços do caso de carga em análise linear. A carga crítica é λ vezes o
/// carregamento. Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed.,
/// seção 14.5 (eqs. 14.5-2 a 14.5-5); Timoshenko e Gere, Theory of Elastic Stability.
/// </summary>
/// <remarks>
/// Entram na rigidez geométrica os esforços das barras — normal (flexão e torção), momentos, cortantes e torção, com a
/// rigidez de empenamento onde a seção tem Cw: flambagem por flexão, por torção, flexo-torção e lateral — e os esforços de membrana das cascas (flambagem de
/// placas e de chapas no próprio plano). Na barra ficam de fora a assimetria da seção e a distância do centro de torção ao
/// centroide (perfil U, cantoneira, tê). Momento aplicado em nó livre para girar vale como semitangencial (McGuire, apêndice A). É a flambagem
/// clássica: ignora as deformações anteriores à flambagem e as imperfeições, por isso a carga calculada é um limite superior
/// e não substitui a verificação da norma. Discretize as barras para a carga crítica convergir: duas ou mais nas
/// comprimidas; com 4 a flambagem lateral sai até 5% alta, com 8, 1%.
/// </remarks>
public static class BucklingAnalysis
{
    /// <summary>Calcula os primeiros modos de flambagem (fatores positivos, em ordem crescente).</summary>
    public static BucklingResult Run(
        StructuralModel model,
        LoadCase loadCase,
        int modes = 1)
    {
        using var scope = AnalysisScope.Enter("flambagem");
        return RunCore(model, loadCase, modes);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static BucklingResult Run(
        StructuralModel model,
        LoadCase loadCase,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        int modes = 1)
    {
        using var scope = AnalysisScope.Enter("flambagem", cancellationToken, progress);
        return RunCore(model, loadCase, modes);
    }

    /// <summary>
    /// Só com o esforço normal das barras, sem momento, cortante, torção nem empenamento: para comparar com programas cuja
    /// rigidez geométrica de barra é a do P-Delta (OpenSees). Não acha a flambagem lateral nem a por torção.
    /// </summary>
    public static BucklingResult RunAxialOnly(StructuralModel model, LoadCase loadCase, int modes = 1)
    {
        using var scope = AnalysisScope.Enter("flambagem");
        return RunCore(model, loadCase, modes, axialOnly: true);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static BucklingResult RunCore(StructuralModel model, LoadCase loadCase, int modes = 1, bool axialOnly = false)
    {
        if (modes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(modes));
        }

        // Com barras de um só sentido ou base que descola, a flambagem é calculada em torno do estado de equilíbrio
        // do caso: barras frouxas fora, contato com a base como ficou.
        var factors = new LinearStaticAnalysis.FactorCache();
        var linear = LinearStaticAnalysis.Run(model, loadCase, factors);
        var state = linear.Active;
        var axial = PDeltaAnalysis.AxialForces(model, linear);
        LinearStaticAnalysis.RunOnce(
            model,
            loadCase,
            new LinearStaticAnalysis.SolveOptions
            {
                AxialForces = axial, SeparateGeometric = true, MemberState = axialOnly ? null : linear, ShellMembrane = PDeltaAnalysis.ShellMembrane(model, linear),
                SolidStresses = PDeltaAnalysis.SolidStresses(model, linear),
                ShellMembraneNodes = PDeltaAnalysis.ShellMembraneNodes(model, linear),
                Inactive = state?.Inactive ?? new HashSet<int>(),
                HalvePairs = true,
                FoundationContact = state?.FoundationContact,
                LiftedShells = state?.LiftedShells ?? new HashSet<int>(),
                Factors = factors,
            },
            out var snapshot);

        var notes = linear.Diagnostics.ToList();
        if (snapshot.LockedExtra)
        {
            notes.Add(new Diagnostic(
                "GEOMETRICA_ROTACAO_TRAVADA",
                "A rigidez geométrica nas rotações travadas (nós só com barras rotuladas ou de treliça) foi desprezada: nenhuma barra dá rigidez a essa rotação."));
        }

        var result = new List<BucklingMode>();
        var n = snapshot.Independent.Length;
        if (snapshot.Extra is null || n == 0)
        {
            notes.Add(new Diagnostic("FLAMBAGEM_SEM_MEMBRANA", "Nenhuma barra ou casca tem esforço de membrana neste caso de carga: não há flambagem a calcular."));
            return Result(loadCase.Name, result, notes);
        }

        var chol = factors.Find(snapshot.Stiffness) ?? Cholesky.TryFactor(snapshot.Stiffness, out _)
            ?? throw new InvalidOperationException("A matriz de rigidez não é positiva definida.").With("RIGIDEZ_NAO_POSITIVA");
        // Os subespaços acham os μ de maior módulo; com tração forte (sucção do vento) os negativos podem encher o
        // subespaço e deixar de fora os fatores positivos. Sem positivos bastantes, o subespaço cresce (×4, até 3
        // vezes) e, se ainda faltar, a solução completa decide.
        (double[] Values, double[][] Vectors)? subspace = null;
        var missed = false;
        if (n >= GeneralizedEigen.SubspaceFrom)
        {
            for (var (ask, tries) = (modes, 0); tries < 4 && ask <= n; (ask, tries) = (ask * 4, tries + 1))
            {
                subspace = GeneralizedEigen.SolveLargest(chol, snapshot.Extra, -1.0, ask);
                // Muitos fatores quase iguais (barras repetidas) travam o subespaço pequeno: um mais largo converge em
                // segundos, contra a solução completa, que leva perto de um minuto com 2.000 incógnitas.
                subspace ??= GeneralizedEigen.SolveLargest(chol, snapshot.Extra, -1.0, ask, width: Math.Min(n, 8 * (ask + 8)));
                if (subspace is not { } s)
                {
                    break;
                }

                if (s.Values.Take(modes).Count(v => v > 1e-12 * s.Values.Max(Math.Abs)) >= modes
                    && !(missed = HasLowerFactor(snapshot.Stiffness, snapshot.Extra, 1 / s.Values[0])))
                {
                    break;
                }

                // Grande demais para a solução completa: fica com o que os subespaços acharam.
                if (n <= GeneralizedEigen.DenseFallbackLimit)
                {
                    subspace = null;
                }
            }
        }

        double[] values;
        double[][] vectors;
        if (subspace is { } found)
        {
            (values, vectors) = found;
            if (missed)
            {
                notes.Add(new Diagnostic("FLAMBAGEM_FATOR_NAO_CONFIRMADO", "Existe um fator de flambagem menor que o primeiro achado: a busca não chegou a ele neste modelo. Não use o fator desta análise; peça mais modos ou divida o modelo."));
            }
        }
        else
        {
            if (n >= GeneralizedEigen.SubspaceFrom)
            {
                GeneralizedEigen.EnsureDenseFallback(n, "flambagem");
            }

            var kg = snapshot.ReducedExtra!;
            var negative = new double[n, n];
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++)
                {
                    negative[i, j] = -kg[i, j];
                }
            }

            (values, vectors) = GeneralizedEigen.Solve(chol, negative);
        }

        var threshold = 1e-12 * Math.Max(Math.Abs(values[0]), Math.Abs(values[^1]));
        for (var e = 0; e < values.Length && result.Count < modes; e++)
        {
            if (values[e] <= threshold)
            {
                break;
            }

            result.Add(new BucklingMode(result.Count + 1, 1.0 / values[e], Normalized(snapshot, vectors[e])));
        }

        if (result.Count == 0)
        {
            notes.Add(new Diagnostic("FLAMBAGEM_SEM_FATOR_POSITIVO", "Nenhum fator de flambagem positivo: os esforços deste caso não flambam a estrutura. A flambagem lateral de uma viga só aparece com a barra dividida em dois ou mais trechos."));
        }
        else if (snapshot.FollowerAsymmetry > 0.02)
        {
            result = Nonsymmetric(snapshot, result, vectors, values, notes);
        }

        return Result(loadCase.Name, result, notes);
    }

    private static BucklingResult Result(string name, IReadOnlyList<BucklingMode> modes, IReadOnlyList<Diagnostic> notes) =>
        new(name, modes, notes.Select(d => d.Message).ToArray()) { Diagnostics = notes };

    /// <summary>
    /// Diz se há fator positivo menor que <paramref name="factor"/>: logo abaixo do primeiro fator, K + λ·G ainda é
    /// positiva definida; pivô negativo ali é modo que a busca pulou (sequência de Sturm: McGuire, Gallagher e Ziemian,
    /// Matrix Structural Analysis, 2ª ed., cap. 12; Bathe, Finite Element Procedures, 2ª ed., seção 11.4.3). Custa uma
    /// fatoração. Confirma só o primeiro fator, que é o que governa.
    /// </summary>
    internal static bool HasLowerFactor(SparseMatrix k, SparseMatrix g, double factor) =>
        Cholesky.TryFactor(Shifted(k, g, 0.99 * factor), out _, relativeTolerance: 0) is null;

    /// <summary>K + σ·G.</summary>
    private static SparseMatrix Shifted(SparseMatrix k, SparseMatrix g, double sigma)
    {
        var shifted = new SparseMatrix(k.Size);
        for (var i = 0; i < k.Size; i++)
        {
            foreach (var (j, v) in k.Row(i))
            {
                shifted[i, j] += v;
            }

            foreach (var (j, v) in g.Row(i))
            {
                shifted[i, j] += sigma * v;
            }
        }

        return shifted;
    }

    /// <summary>Maior número de incógnitas para a correção não simétrica (matriz cheia).</summary>
    internal const int NonsymmetricLimit = 2500;

    /// <summary>
    /// Pressão seguidora em superfície aberta: a rigidez de carga completa G = G_sim + G_anti não é simétrica, e o
    /// problema (K + λ·G)·x = 0 é resolvido por iteração inversa com deslocamento, partindo de cada modo simetrizado
    /// (λ = σ − 1/ν, com ν o autovalor dominante de (K + σG)⁻¹·G; σ é atualizado a cada dez iterações). Se a iteração
    /// não converge para um autovalor real, os autovalores mais próximos são complexos: a instabilidade é dinâmica
    /// (flutter, Bolotin, Nonconservative Problems of the Theory of Elastic Stability, 1963) e não há carga crítica
    /// estática; o fator simetrizado fica, com o aviso.
    /// </summary>
    private static List<BucklingMode> Nonsymmetric(
        LinearStaticAnalysis.Snapshot snapshot, List<BucklingMode> modes, double[][] vectors, double[] values, List<Diagnostic> notes)
    {
        var n = snapshot.Independent.Length;
        if (snapshot.FollowerSkew is null)
        {
            return modes;
        }

        if (n > NonsymmetricLimit)
        {
            // Modelo grande: iteração inversa com o sistema não simétrico resolvido por GMRES.
            var sparse = new List<BucklingMode>();
            var index = 0;
            foreach (var mode in modes)
            {
                while (index < values.Length && Math.Abs(1.0 / values[index] - mode.Factor) > 1e-9 * Math.Abs(mode.Factor))
                {
                    index++;
                }

                var (lambda, x, converged) = RefineSparse(snapshot.Stiffness, snapshot.Extra!, snapshot.FollowerSkew, mode.Factor, vectors[Math.Min(index, vectors.Length - 1)]);
                index++;
                sparse.Add(Report(mode, lambda, x, converged));
            }

            return sparse;
        }

        BucklingMode Report(BucklingMode mode, double lambda, double[] x, bool converged)
        {
            if (converged && lambda > 0)
            {
                notes.Add(Diagnostic.Create(
                    "FLAMBAGEM_FATOR_NAO_SIMETRICO",
                    $"Modo {mode.Number}: a rigidez de carga da pressão seguidora não é simétrica (parte antissimétrica de " +
                    $"{snapshot.FollowerAsymmetry:P0}); o fator foi recalculado com a matriz completa: {mode.Factor:G5} (simetrizado) → {lambda:G5}.",
                    ("modo", mode.Number),
                    ("assimetria", snapshot.FollowerAsymmetry),
                    ("simetrizado", mode.Factor),
                    ("fator", lambda)));
                return new BucklingMode(mode.Number, lambda, Normalized(snapshot, x));
            }

            notes.Add(Diagnostic.Create(
                "FLAMBAGEM_FLUTTER",
                $"Modo {mode.Number}: com a rigidez de carga completa (não simétrica) a iteração não acha autovalor real perto " +
                $"de {mode.Factor:G5}: os autovalores próximos são complexos, a instabilidade é dinâmica (flutter) e não há carga " +
                "crítica estática; o fator simetrizado é só indicativo. Confira com a análise de grandes deslocamentos ou dinâmica.",
                ("modo", mode.Number),
                ("simetrizado", mode.Factor)));
            return mode;
        }

        var k = snapshot.Stiffness.ToDense();
        var g = (double[,])snapshot.ReducedExtra!.Clone();
        var skew = snapshot.FollowerSkew.ToDense();
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                g[i, j] += skew[i, j];
            }
        }

        var corrected = new List<BucklingMode>();
        var vectorIndex = 0;
        foreach (var mode in modes)
        {
            while (vectorIndex < values.Length && Math.Abs(1.0 / values[vectorIndex] - mode.Factor) > 1e-9 * Math.Abs(mode.Factor))
            {
                vectorIndex++;
            }

            var (lambda, x, converged) = Refine(k, g, mode.Factor, vectors[Math.Min(vectorIndex, vectors.Length - 1)]);
            vectorIndex++;
            corrected.Add(Report(mode, lambda, x, converged));
        }

        return corrected;
    }

    /// <summary>
    /// Iteração inversa com deslocamento para (K + λ·G)·x = 0 com G não simétrica, partindo de (λ0, x0). Devolve o
    /// autovalor real mais próximo e o vetor, ou Converged = falso se a iteração não converge (autovalores complexos).
    /// </summary>
    internal static (double Lambda, double[] Vector, bool Converged) Refine(double[,] k, double[,] g, double lambda0, double[] x0)
    {
        var n = x0.Length;
        double[] Multiply(double[,] m, double[] v)
        {
            var r = new double[n];
            for (var i = 0; i < n; i++)
            {
                var sum = 0.0;
                for (var j = 0; j < n; j++)
                {
                    sum += m[i, j] * v[j];
                }

                r[i] = sum;
            }

            return r;
        }

        static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();

        var x = (double[])x0.Clone();
        var lambda = lambda0;
        Func<double[], double[]>? solve = null;
        var sigma = double.NaN;
        for (var iteration = 0; iteration < 300; iteration++)
        {
            if (iteration % 10 == 0)
            {
                sigma = lambda * (1 + 1e-7) + (lambda == 0 ? 1e-9 : 0);
                var a = new double[n, n];
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        a[i, j] = k[i, j] + sigma * g[i, j];
                    }
                }

                solve = Linear.DenseLu.Factor(a)?.Solve;
                if (solve is null)
                {
                    return (sigma, x, true);
                }
            }

            var norm = Math.Sqrt(Dot(x, x));
            for (var i = 0; i < n; i++)
            {
                x[i] /= norm;
            }

            var y = solve!(Multiply(g, x));
            var next = sigma - 1 / Dot(y, x);
            var size = Math.Sqrt(Dot(y, y));
            x = y.Select(v => v / size).ToArray();
            var kx = Multiply(k, x);
            var gx = Multiply(g, x);
            var residual = Math.Sqrt(kx.Zip(gx, (p, q) => (p + next * q) * (p + next * q)).Sum()) / Math.Sqrt(Dot(kx, kx));
            var settled = Math.Abs(next - lambda) <= 1e-10 * Math.Abs(next) && residual < 1e-7;
            lambda = next;
            if (settled)
            {
                return (lambda, x, true);
            }
        }

        return (lambda, x, false);
    }

    /// <summary>
    /// Como <see cref="Refine"/>, para matrizes esparsas: deslocamento fixo σ = 0,97·λ0 (abaixo do primeiro autovalor
    /// simetrizado, onde K + σ·G_sim é positiva definida e serve de pré-condicionador fatorado por Cholesky) e o sistema
    /// não simétrico (K + σ·G)·y = G·x resolvido por GMRES.
    /// </summary>
    internal static (double Lambda, double[] Vector, bool Converged) RefineSparse(
        SparseMatrix k, SparseMatrix symmetric, SparseMatrix skew, double lambda0, double[] x0)
    {
        var n = x0.Length;
        var sigma = 0.97 * lambda0;
        var preconditioner = Cholesky.TryFactor(Shifted(k, symmetric, sigma), out _);
        if (preconditioner is null)
        {
            return (lambda0, x0, false);
        }

        double[] G(double[] v)
        {
            var a = symmetric.Multiply(v);
            var b = skew.Multiply(v);
            for (var i = 0; i < n; i++)
            {
                a[i] += b[i];
            }

            return a;
        }

        double[] A(double[] v)
        {
            var a = k.Multiply(v);
            var b = G(v);
            for (var i = 0; i < n; i++)
            {
                a[i] += sigma * b[i];
            }

            return a;
        }

        static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();
        var x = (double[])x0.Clone();
        var lambda = lambda0;
        for (var iteration = 0; iteration < 500; iteration++)
        {
            var norm = Math.Sqrt(Dot(x, x));
            for (var i = 0; i < n; i++)
            {
                x[i] /= norm;
            }

            var (y, solved, _) = Linear.Gmres.Solve(A, preconditioner.Solve, G(x), 1e-12);
            if (!solved)
            {
                return (lambda, x, false);
            }

            var next = sigma - 1 / Dot(y, x);
            var size = Math.Sqrt(Dot(y, y));
            x = y.Select(v => v / size).ToArray();
            var kx = k.Multiply(x);
            var gx = G(x);
            var residual = Math.Sqrt(kx.Zip(gx, (p, q) => (p + next * q) * (p + next * q)).Sum()) / Math.Sqrt(Dot(kx, kx));
            var settled = Math.Abs(next - lambda) <= 1e-10 * Math.Abs(next) && residual < 1e-7;
            lambda = next;
            if (settled)
            {
                return (lambda, x, true);
            }
        }

        return (lambda, x, false);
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
