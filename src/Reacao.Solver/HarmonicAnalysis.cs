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
        IReadOnlyDictionary<int, double>? axial = null;
        IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)>? membrane = null;
        if (massOptions.StiffnessCase is not null)
        {
            PDeltaAnalysis.Solve(model, massOptions.StiffnessCase, 1e-9, out axial, out var shellMembrane);
            membrane = shellMembrane;
        }

        LinearStaticAnalysis.RunOnce(
            model,
            loadCase,
            new LinearStaticAnalysis.SolveOptions { AxialForces = axial, ShellMembrane = membrane, Mass = massOptions.Mass, NodalMasses = massOptions.NodalMasses },
            out var snapshot);
        var k = snapshot.ReducedStiffness;
        var m = snapshot.ReducedExtra!;
        var f = snapshot.ReducedLoad;
        var n = f.Length;
        var w = angularFrequency;
        var damped = massProportional != 0 || stiffnessProportional != 0;
        double[] inPhase;
        var quadrature = new double[n];
        try
        {
            if (!damped)
            {
                var dynamic = new double[n, n];
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        dynamic[i, j] = k[i, j] - w * w * m[i, j];
                    }
                }

                inPhase = DenseLu.Solve(dynamic, f);
            }
            else
            {
                // u = a·sen + b·cos:  (K − Ω²M)·a − ΩC·b = F;  ΩC·a + (K − Ω²M)·b = 0.
                var system = new double[2 * n, 2 * n];
                var rhs = new double[2 * n];
                for (var i = 0; i < n; i++)
                {
                    rhs[i] = f[i];
                    for (var j = 0; j < n; j++)
                    {
                        var d = k[i, j] - w * w * m[i, j];
                        var c = w * (massProportional * m[i, j] + stiffnessProportional * k[i, j]);
                        system[i, j] = d;
                        system[i, n + j] = -c;
                        system[n + i, j] = c;
                        system[n + i, n + j] = d;
                    }
                }

                var solution = DenseLu.Solve(system, rhs);
                inPhase = solution.Take(n).ToArray();
                quadrature = solution.Skip(n).ToArray();
            }
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException(
                "A frequência da excitação coincide com uma frequência natural e não há amortecimento: a resposta é ilimitada (ressonância).");
        }

        return new HarmonicResult(
            w,
            ModalAnalysis.Recover(model, axial, inPhase, loadCase),
            ModalAnalysis.Recover(model, axial, quadrature));
    }
}
