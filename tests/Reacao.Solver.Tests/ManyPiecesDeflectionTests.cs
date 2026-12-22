using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// A carga uniforme repartida em 200 pedaços (como o vento repartido pelos panos) dá a mesma linha elástica e os mesmos
/// esforços da carga inteira. Viga biapoiada de 6 m com q = 10 kN/m: w(x) = q·x·(L³ − 2L·x² + x³)/(24·EI) e
/// M(x) = q·x·(L − x)/2 (Gere, Mecânica dos Materiais, cap. 9, tabela de flechas de vigas simples).
/// </summary>
public class ManyPiecesDeflectionTests
{
    private const double L = 6, Q = 10;

    [Fact]
    public void Carga_em_200_pedacos_da_a_linha_elastica_da_carga_inteira()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, L, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = new LoadCase("q");
        for (var k = 0; k < 200; k++)
            lc.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -Q, -Q, L * k / 200, L * (k + 1) / 200));
        var r = LinearStaticAnalysis.Run(model, model.AddLoadCase(lc));

        double[] xs = [0.75, 1.5, 3.0, 4.2];
        var along = r.DeflectionsAlong(1, xs);
        for (var i = 0; i < xs.Length; i++)
        {
            var x = xs[i];
            Near(-Q * x * (L * L * L - 2 * L * x * x + x * x * x) / (24 * EI), along[i].Uz, relative: 1e-6, absolute: 1e-12);
            Near(Q * x * (L - x) / 2, Math.Abs(r.InternalForcesAt(1, x).My), relative: 1e-9);
        }
    }
}
