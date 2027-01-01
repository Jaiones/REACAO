using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Carga crítica inelástica pelo módulo tangente: fator λ, o fator elástico e o τ = E_t/E de cada barra comprimida nessa carga.
/// </summary>
public sealed record TangentModulusResult(
    string LoadCaseName, double Factor, double ElasticFactor, IReadOnlyDictionary<int, double> Tau, BucklingMode? Mode,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Flambagem fora do regime elástico: a rigidez à flexão de cada barra comprimida cai para τ·E·I, com τ da curva de coluna
/// do CRC, τ = 1 até P/P_y = 0,5 e τ = 4·(P/P_y)·(1 − P/P_y) acima (McGuire, Gallagher e Ziemian, Matrix Structural
/// Analysis, 2ª ed., cap. 10; é o τ_b da AISC 360-16, C2.3). Numa coluna isolada dá P_cr = P_y·(1 − P_y/(4·P_e)) quando
/// P_e &gt; P_y/2, a curva do CRC. O fator λ é a raiz de λ_e(τ(λ)) = λ, procurada entre zero e o menor entre o fator
/// elástico e o de escoamento da barra mais comprimida.
/// </summary>
/// <remarks>
/// Vale para barras com f_y no material (aço). As outras ficam com τ = 1, com aviso. Os esforços normais que dão P/P_y
/// são os da análise elástica do caso; a forma do modo e a rigidez geométrica são as da estrutura com τ. É um limite
/// superior como a flambagem linear: não inclui imperfeições nem tensões residuais além das que a curva do CRC já conta.
/// </remarks>
public static class TangentModulusBuckling
{
    private const double Tolerance = 1e-6;

    public static TangentModulusResult Run(StructuralModel model, LoadCase loadCase)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(loadCase);
        var elastic = BucklingAnalysis.Run(model, loadCase);
        var notes = elastic.Diagnostics.ToList();
        if (elastic.Modes.Count == 0)
        {
            return new(loadCase.Name, double.NaN, double.NaN, new Dictionary<int, double>(), null, notes);
        }

        var lambdaE = elastic.Modes[0].Factor;
        var linear = LinearStaticAnalysis.Run(model, loadCase);
        // Razão |N|/P_y por barra comprimida com f_y conhecido.
        var ratio = new Dictionary<int, double>();
        var unknown = 0;
        foreach (var m in model.Members)
        {
            var n = linear.AxialForceAt(m.Id, m.Length / 2);
            if (!(n < 0))
            {
                continue;
            }

            if (m.Material.Fy is { } fy && fy > 0 && m.Section.Area > 0)
            {
                ratio[m.Id] = -n / (fy * m.Section.Area);
            }
            else
            {
                unknown++;
            }
        }

        if (unknown > 0)
        {
            notes.Add(new Diagnostic("MODULO_TANGENTE_SEM_FY",
                $"{unknown} barra(s) comprimida(s) sem f_y no material ficaram com o módulo elástico na carga crítica inelástica."));
        }

        var tau = new Dictionary<int, double>();
        if (ratio.Count == 0 || lambdaE * ratio.Values.Max() <= 0.5)
        {
            foreach (var id in ratio.Keys)
            {
                tau[id] = 1;
            }

            return new(loadCase.Name, lambdaE, lambdaE, tau, elastic.Modes[0], notes);
        }

        var copy = ModelFile.FromJson(ModelFile.ToJson(model));
        var copyCase = Case(model, copy, loadCase);
        var originals = copy.Members.ToDictionary(m => m.Id);
        BucklingMode? mode = null;
        double Gap(double lambda)
        {
            foreach (var (id, r) in ratio)
            {
                var p = Math.Min(lambda * r, 1);
                tau[id] = p <= 0.5 ? 1 : Math.Max(4 * p * (1 - p), 1e-6);
                var own = originals[id];
                var k = own.Modifiers ?? new StiffnessModifiers();
                copy.ReplaceMember(own.WithModifiers(k with { BendingY = k.BendingY * tau[id], BendingZ = k.BendingZ * tau[id] }));
            }

            var reduced = BucklingAnalysis.Run(copy, copyCase);
            mode = reduced.Modes.Count > 0 ? reduced.Modes[0] : null;
            return (mode?.Factor ?? 0) - lambda;
        }

        // g(λ) = λ_e(τ(λ)) − λ cai com λ: g(0) = λ_e > 0 e g(hi) ≤ 0. Regula falsi de Illinois.
        var (lo, glo) = (0.0, lambdaE);
        var hi = Math.Min(lambdaE, 1 / ratio.Values.Max());
        var ghi = Gap(hi);
        var root = hi;
        if (ghi < 0)
        {
            var side = 0;
            for (var i = 0; i < 60; i++)
            {
                root = (lo * ghi - hi * glo) / (ghi - glo);
                var g = Gap(root);
                if (Math.Abs(g) <= Tolerance * root || hi - lo <= Tolerance * root)
                {
                    break;
                }

                if (g > 0)
                {
                    (lo, glo) = (root, g);
                    if (side == 1)
                    {
                        ghi /= 2;
                    }

                    side = 1;
                }
                else
                {
                    (hi, ghi) = (root, g);
                    if (side == -1)
                    {
                        glo /= 2;
                    }

                    side = -1;
                }
            }
        }

        return new(loadCase.Name, root, lambdaE, new Dictionary<int, double>(tau), mode, notes);
    }

    /// <summary>O caso na cópia: o caso do modelo pelo nome, ou a combinação de mesmo nome montada na cópia.</summary>
    private static LoadCase Case(StructuralModel model, StructuralModel copy, LoadCase loadCase)
    {
        if (model.LoadCases.Contains(loadCase))
        {
            return copy.LoadCases.First(c => c.Name == loadCase.Name);
        }

        return copy.Combinations.FirstOrDefault(c => c.Name == loadCase.Name) is { } combination
            ? LoadCase.FromCombination(combination)
            : throw new ArgumentException("O caso precisa ser do modelo ou vir de uma combinação dele.", nameof(loadCase));
    }
}
