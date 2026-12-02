using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Resposta em regime permanente a um carregamento F·sen(Ωt). A resposta é u(t) = InPhase·sen(Ωt) + Quadrature·cos(Ωt);
/// a amplitude de qualquer grandeza linear é a raiz da soma dos quadrados das duas parcelas.
/// </summary>
public sealed record HarmonicResult(double AngularFrequency, AnalysisResult InPhase, AnalysisResult Quadrature)
{
    /// <summary>Amplitude de uma grandeza linear (deslocamento, reação, esforço).</summary>
    public double Amplitude(Func<AnalysisResult, double> quantity)
    {
        var a = quantity(InPhase);
        var b = quantity(Quadrature);
        return Math.Sqrt(a * a + b * b);
    }
}

/// <summary>
/// Análise harmônica em regime permanente: (K − Ω²·M)·u = F sem amortecimento, ou o sistema acoplado das parcelas
/// em fase e em quadratura com amortecimento de Rayleigh C = a·M + b·K.
/// Referências: Paz, Structural Dynamics: Theory and Computation (resposta harmônica de sistemas contínuos e
/// discretos); Cook, Malkus e Plesha, 3ª ed., seção 13.2 (equações dinâmicas).
/// </summary>
public static class HarmonicAnalysis
{
    /// <param name="loadCase">Carregamento que varia com sen(Ωt).</param>
    /// <param name="angularFrequency">Frequência circular Ω da excitação (rad por unidade de tempo).</param>
    public static HarmonicResult Run(
        StructuralModel model,
        LoadCase loadCase,
        double angularFrequency,
        ModalOptions? massOptions = null,
        double massProportional = 0,
        double stiffnessProportional = 0)
    {
        massOptions ??= new ModalOptions();
        var state = massOptions.StiffnessCase is null ? null : StiffnessState.From(model, massOptions.StiffnessCase);
        LinearStaticAnalysis.RunOnce(model, loadCase, StiffnessState.Options(state, massOptions), out var snapshot);
        // Rigidez dinâmica K − Ω²·M + i·Ω·C, esparsa: u = Re(U)·sen(Ωt) + Im(U)·cos(Ωt).
        var k = snapshot.Stiffness;
        var m = snapshot.Extra!;
        var f = snapshot.ReducedLoad;
        var n = f.Length;
        var w = angularFrequency;
        var damped = massProportional != 0 || stiffnessProportional != 0;
        var real = new SparseMatrix(n);
        var imaginary = damped ? new SparseMatrix(n) : null;
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in k.Row(i))
            {
                real[i, j] += value;
                if (imaginary is not null && stiffnessProportional != 0)
                {
                    imaginary[i, j] += w * stiffnessProportional * value;
                }
            }

            foreach (var (j, value) in m.Row(i))
            {
                real[i, j] -= w * w * value;
                if (imaginary is not null && massProportional != 0)
                {
                    imaginary[i, j] += w * massProportional * value;
                }
            }
        }

        double[] inPhase;
        double[] quadrature;
        try
        {
            var solution = ComplexSkyline.Solve(real, imaginary, f);
            inPhase = solution.Select(x => x.Real).ToArray();
            quadrature = solution.Select(x => x.Imaginary).ToArray();
        }
        catch (InvalidOperationException)
        {
            // A fatoração em perfil não pivota: um pivô nulo pode ser só de ordem (matriz indefinida e regular). Até
            // 3000 incógnitas confirma com LU de pivotamento parcial no sistema real equivalente [A −B; B A]; só se ele
            // também for singular a matriz dinâmica é singular de fato.
            if (n > 3000)
            {
                throw new InvalidOperationException(
                    "A fatoração da rigidez dinâmica achou pivô nulo e o modelo é grande demais para a confirmação com pivotamento: pode ser ressonância (frequência da excitação igual a uma natural, sem amortecimento) ou falha numérica. Afaste um pouco a frequência ou acrescente amortecimento.").With("HARMONICA_PIVO_NULO");
            }

            var block = new double[2 * n, 2 * n];
            for (var i = 0; i < n; i++)
            {
                foreach (var (j, value) in real.Row(i))
                {
                    block[i, j] = value;
                    block[n + i, n + j] = value;
                }

                if (imaginary is not null)
                {
                    foreach (var (j, value) in imaginary.Row(i))
                    {
                        block[i, n + j] = -value;
                        block[n + i, j] = value;
                    }
                }
            }

            var lu = Linear.DenseLu.Factor(block);
            if (lu is null)
            {
                throw new InvalidOperationException(damped
                    ? "A rigidez dinâmica é singular mesmo com amortecimento (amortecimento que não alcança o modo excitado): a resposta é ilimitada nessa frequência."
                    : "A frequência da excitação coincide com uma frequência natural e não há amortecimento: a resposta é ilimitada (ressonância).").With(damped ? "HARMONICA_SINGULAR_AMORTECIDA" : "HARMONICA_RESSONANCIA");
            }

            var rhs = new double[2 * n];
            Array.Copy(f, rhs, n);
            var x = lu.Value.Solve(rhs);
            inPhase = x.Take(n).ToArray();
            quadrature = x.Skip(n).ToArray();
        }

        return new HarmonicResult(
            w,
            ModalAnalysis.Recover(model, state, inPhase, loadCase),
            ModalAnalysis.Recover(model, state, quadrature));
    }
}
