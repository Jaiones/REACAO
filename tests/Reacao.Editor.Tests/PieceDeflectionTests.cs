using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flecha pela peça (ADR 00197): viga biapoiada de 6 m dividida em duas barras de 3 m. Unidas numa peça, a flecha é
/// a do vão inteiro, 5·q·L⁴/(384·E·I) (Gere e Goodno, Mecânica dos Materiais, 7ª ed., tabela G.2, caso 1) mais q·L²/(8·G·Av)
/// do cortante (Timoshenko e Gere, Mechanics of Materials, viga de Timoshenko); sem a
/// peça, cada barra mede contra a própria corda e a flecha some (o nó do meio desce junto).
/// </summary>
public class PieceDeflectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Peca_mede_a_flecha_no_vao_inteiro(bool piece)
    {
        const double l = 6, q = 10;
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var c = m.AddPlaneNode(3, l / 2, 0);
        var b = m.AddPlaneNode(2, l, 0);
        var left = m.AddMember(new Member(1, a, c, SampleModels.W, SampleModels.Steel));
        var right = m.AddMember(new Member(2, c, b, SampleModels.W, SampleModels.Steel));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.RollerZ(b));
        var load = new LoadCase("q").Add(new MemberUniformLoad(left, LoadDirection.GlobalZ, -q)).Add(new MemberUniformLoad(right, LoadDirection.GlobalZ, -q));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELS", [(load, 1.0)]));
        if (piece)
            m.SetPiece(new MemberPiece("V1", [1, 2]));

        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        var exact = 5 * q * Math.Pow(l, 4) / (384 * SampleModels.Steel.ElasticModulus * SampleModels.W.InertiaY)
            + q * l * l / (8 * SampleModels.Steel.ShearModulus * SampleModels.W.ShearAreaZ); // parcela do cortante (Timoshenko)
        var d = forces.Deflection(1, "ELS")!.Value;
        if (piece)
            Assert.Equal(exact, d, exact * 2e-3);
        else
            Assert.True(d < 0.4 * exact);
    }
}
