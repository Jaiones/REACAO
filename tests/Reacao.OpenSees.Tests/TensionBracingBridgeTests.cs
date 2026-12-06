using System.Text.RegularExpressions;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// 2ª ordem com tirantes (issue #101, item 3). No OpenSees o tirante vai como treliça (Truss) de material bilinear,
/// resolvida por Newton junto com as barras de transformação PDelta; a Truss não tem rigidez geométrica, e a
/// diferença que isso dá está no catálogo ("tirante-segunda-ordem"). No Reação, P-Delta iterado com o conjunto de
/// barras frouxas.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TensionBracingBridgeTests : BridgeTestBase
{
    public TensionBracingBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static string ShedJson() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Modelos", "galpao-20x18.reacao"));

    /// <summary>Galpão de exemplo (20 × 18 m) com as oito diagonais de contraventamento só de tração.</summary>
    internal static StructuralModel Shed() =>
        ModelFile.FromJson(Regex.Replace(ShedJson(), "(\"behavior\": \"Truss\",(?:[^{}]*?))\"axialLimit\": \"None\"", "$1\"axialLimit\": \"TensionOnly\""));

    private static StaticAnalysis Elu02(StructuralModel m, bool secondOrder) =>
        new(LoadCase.FromCombination(m.Combinations.Single(c => c.Name.StartsWith("ELU 02", StringComparison.Ordinal))), secondOrder);

    /// <summary>Pórtico plano com um par de tirantes em X e vento: o da esquerda trabalha, o outro fica frouxo.</summary>
    private static (StructuralModel Model, LoadCase Load) TiedPortal()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        var n3 = model.AddPlaneNode(3, 0, 3);
        var n4 = model.AddPlaneNode(4, 5, 3);
        var column = Section.Plane("perfil", 0.008, 1.2e-4);
        var bar = Section.Plane("barra", 0.0008, 1e-8);
        model.AddMember(new Member(1, n1, n3, column, steel));
        model.AddMember(new Member(2, n2, n4, column, steel));
        model.AddMember(new Member(3, n3, n4, column, steel));
        model.AddMember(new Member(4, n1, n4, bar, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n2, n3, bar, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var load = model.AddLoadCase(new LoadCase("vento", includeSelfWeight: true).Add(new NodalLoad(n3, Fx: 30, Fz: -200)).Add(new NodalLoad(n4, Fz: -200)));
        return (model, load);
    }

    [Fact]
    public async Task Portico_com_tirantes_em_2a_ordem()
    {
        var (model, load) = TiedPortal();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-9);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.TensionTie, report.Explanations);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.Equal(0, reacao.Statics[0].EndForces[5].FxJ, 9);
        Assert.True(reacao.Statics[0].EndForces[4].FxJ > 0);
        Assert.Equal(0, opensees.Results.Statics[0].EndForces[5].FxJ, 9);
        foreach (var s in report.Summaries)
        {
            Assert.InRange(s.MaxRelativeDifference, 0, 5e-3);
        }
    }

    /// <summary>
    /// Galpão, ELU 02 (1,0 G + 1,4 V0), os oito tirantes trabalhando. Em 1ª ordem os motores coincidem (o peso dos
    /// tirantes vai aos nós e volta às pontas como no Reação). Em 2ª ordem, o mesmo galpão com as diagonais como
    /// treliça comum dá a referência da diferença dos pórticos; o tirante sem rigidez geométrica soma pouco a ela.
    /// </summary>
    [Fact]
    public async Task Galpao_com_tirantes_em_2a_ordem()
    {
        var shed = Shed();
        Assert.Equal(8, shed.Members.Count(m => m.AxialLimit == AxialLimit.TensionOnly));
        var plain = ModelFile.FromJson(ShedJson());

        var (first, _, _) = await CompareAsync(shed, new EngineAnalysis[] { Elu02(shed, false) });
        Assert.True(first.Agrees);

        var (ties, reacao, opensees) = await CompareAsync(shed, new EngineAnalysis[] { Elu02(shed, true) }, tolerance: 1e-9);
        var (reference, _, _) = await CompareAsync(plain, new EngineAnalysis[] { Elu02(plain, true) }, tolerance: 1e-9);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.TensionTie, ties.Explanations);
        Assert.DoesNotContain(ties.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.All(reacao.Statics[0].EndForces.Where(f => f.Key >= 40), f => Assert.True(f.Value.FxJ > 0));
        foreach (var s in ties.Summaries)
        {
            var r = reference.Summaries.Single(x => x.Quantity == s.Quantity);
            Output.WriteLine($"{s.Quantity}: tirantes {s.MaxRelativeDifference:E2}, treliça comum {r.MaxRelativeDifference:E2}");
            Assert.InRange(s.MaxRelativeDifference, 0, 4e-3);
        }

        // Força nos tirantes.
        foreach (var id in Enumerable.Range(40, 8))
        {
            var a = reacao.Statics[0].EndForces[id].FxJ;
            var b = opensees.Results.Statics[0].EndForces[id].FxJ;
            Assert.Equal(a, b, Math.Abs(a) * 1e-3);
        }
    }
}
