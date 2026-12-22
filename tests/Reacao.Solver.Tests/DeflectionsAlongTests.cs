using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Deslocamentos em vários pontos de uma vez (a deformada da tela): iguais aos de <see cref="AnalysisResult.DeflectionAt"/>
/// ponto a ponto. Viga biapoiada de 6 m com q = 10 kN/m: w(x) = q·x·(L³ − 2L·x² + x³)/(24·EI), no meio 5qL⁴/(384EI)
/// (Gere, Mecânica dos Materiais, cap. 9, tabela de flechas de vigas simples).
/// </summary>
public class DeflectionsAlongTests
{
    private const double L = 6, Q = 10;

    private static double Elastic(double x) => Q * x * (L * L * L - 2 * L * x * x + x * x * x) / (24 * EI);

    [Fact]
    public void Varios_pontos_de_uma_vez_dao_o_mesmo_que_ponto_a_ponto()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -Q)));
        var r = LinearStaticAnalysis.Run(model, lc);
        var combo = model.AddCombination("1,4·q", (lc, 1.4));
        var c = CombinationAnalysis.Run(model, combo);

        double[] xs = [0, 0.75, 1.5, 3.0, 4.2, 6.0];
        var along = r.DeflectionsAlong(1, xs);
        var combined = c.DeflectionsAlong(1, xs);
        for (var i = 0; i < xs.Length; i++)
        {
            var one = r.DeflectionAt(1, xs[i]);
            Near(one.Uz, along[i].Uz, relative: 1e-12, absolute: 1e-15);
            Near(one.Ux, along[i].Ux, relative: 1e-12, absolute: 1e-15);
            Near(-Elastic(xs[i]), along[i].Uz, relative: 1e-6, absolute: 1e-12);
            Near(c.DeflectionAt(1, xs[i]).Uz, combined[i].Uz, relative: 1e-12, absolute: 1e-15);
            Near(1.4 * along[i].Uz, combined[i].Uz, relative: 1e-9, absolute: 1e-15);
        }

        Near(5 * Q * Math.Pow(L, 4) / (384 * EI), -along[3].Uz, relative: 1e-6);
    }

    /// <summary>
    /// A varredura de 4 pontos de Gauss por trecho é exata na barra prismática com carga concentrada e trapezoidal parcial:
    /// a flecha de cada ponto satisfaz EI·w″ = M(x), aqui conferida pela dupla integral numérica de M com 60 000 passos.
    /// </summary>
    [Fact]
    public void Cargas_com_quebras_dao_a_dupla_integral_do_momento()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -30, 1.7))
            .Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -5, -20, 2.3, 4.9)));
        var r = LinearStaticAnalysis.Run(model, lc);

        const int n = 60000;
        var h = L / n;
        double[] slope = new double[n + 1], w = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            var k = r.InternalForcesAt(1, (i + 0.5) * h).My / EI;
            slope[i + 1] = slope[i] + k * h;
            w[i + 1] = w[i] + (slope[i] + slope[i + 1]) / 2 * h;
        }

        double[] xs = [0.6, 1.7, 2.0, 2.3, 3.0, 4.5, 4.9, 5.7];
        var along = r.DeflectionsAlong(1, xs);
        for (var i = 0; i < xs.Length; i++)
        {
            var at = (int)Math.Round(xs[i] / h);
            Near(w[at] - w[n] * xs[i] / L, along[i].Uz, relative: 1e-6, absolute: 1e-12);
        }
    }
}
