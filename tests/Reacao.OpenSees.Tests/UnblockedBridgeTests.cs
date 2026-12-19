using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Recursos que a ponte bloqueava e passou a exportar (roteiro 7.3c).</summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class UnblockedBridgeTests : BridgeTestBase
{
    public UnblockedBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>
    /// Ponta de um balanço presa em X à ponta de um pilar e em Z à de outro: o nó depende de duas restrições em graus
    /// diferentes. Com restrições por transformação o OpenSees ignoraria a segunda; com multiplicadores de Lagrange as
    /// duas valem, como no Reação.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) DoublyTied()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 3);
        var c = model.AddPlaneNode(3, 5, 0);
        var d = model.AddPlaneNode(4, 5, 3);
        var e = model.AddPlaneNode(5, 2, 0);
        var f = model.AddPlaneNode(6, 2, 3);
        model.AddMember(new Member(1, a, b, Section.Plane("p1", 0.01, 1e-4), steel));
        model.AddMember(new Member(2, c, d, Section.Plane("p2", 0.01, 2e-4), steel));
        model.AddMember(new Member(3, e, f, Section.Plane("p3", 0.01, 3e-4), steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(c));
        model.AddSupport(Support.Fixed(e));
        model.AddEqualConstraint("x", new[] { true, false, false, false, false, false }, b, f);
        model.AddEqualConstraint("z", new[] { false, false, true, false, false, false }, d, f);
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(f, Fx: 10, Fz: -50)).Add(new NodalLoad(d, Fx: 4)));
        return (model, load);
    }

    [Fact]
    public async Task No_dependente_de_duas_restricoes()
    {
        var (model, load) = DoublyTied();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new LargeDisplacementRequest(load) }, tolerance: 1e-8);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains("RESTRICOES = 'Lagrange'", opensees.Export.Script);
        Assert.Equal(reacao.Statics[0].Displacements[4].Uz, reacao.Statics[0].Displacements[6].Uz, 12);
        Assert.NotEqual(0, reacao.Statics[0].Displacements[4].Uz);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Analysis} {s.Quantity} {s.MaxRelativeDifference:E2}")));
    }
}

/// <summary>Recursos desbloqueados no roteiro 7.3c: exportação e bloqueios, sem o OpenSees.</summary>
public class UnblockedExportTests
{
    [Fact]
    public void Duas_restricoes_so_na_estatica()
    {
        var (model, load) = UnblockedBridgeTests.DoublyTied();
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new ModalRequest(2) }).Supported);
        Assert.Contains("set RESTRICOES Lagrange", OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }, ScriptLanguage.Tcl).Script);
        Assert.Contains("RESTRICOES = 'Transformation'", OpenSeesExporter.Export(SpectrumBridgeTests.PlaneFrame(), new EngineAnalysis[] { new ModalRequest(1) }).Script);
    }

}
