using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Fila do João (25/12, "força total"): a redução da NBR 6120 é só consulta. Com usos redutíveis gravados, o memorial tem de
// dizer que ela não foi aplicada, senão quem assina acha que os pilares já estão com a carga reduzida.
public sealed class LoadReductionMemorialTests
{
    private static StructuralModel Column()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 3);
        m.AddSupport(Support.Fixed(a));
        var member = m.AddMember(new Member(1, a, b, new Section("pilar", 0.008, 1.5e-4, 1.5e-4, 1e-7),
            new Material("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel }));
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        q.Add(new NodalLoad(b, 0, 0, -10, 0, 0, 0));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU 1", [(q, 1.5)]) { Kind = CombinationKind.UltimateNormal });
        _ = member;
        return m;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reducible_floors_say_the_reduction_was_not_applied(bool reducible)
    {
        var m = Column();
        m.LoadReductionFloors = [new LoadReductionFloor(3, "escritórios", reducible)];
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var doc = ProjectMemorial.Build(m, set, ApostilaLevel.Technical);

        Assert.Equal(reducible, doc.Outside.Any(l => l.StartsWith("Redução das cargas variáveis da NBR 6120 (6.12) informada nos pisos e não aplicada", StringComparison.Ordinal)));
    }
}
