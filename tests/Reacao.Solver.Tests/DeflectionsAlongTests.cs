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
}
