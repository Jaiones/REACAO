using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Grandes deslocamentos pela ponte (roteiro 7.3b): o LargeDisplacementAnalysis do Reação (corrotacional, Newton em
/// passos de carga iguais) contra o OpenSees com a transformação Corotational nos pórticos e a corotTruss nas treliças.
/// Comparam-se o último passo: deslocamentos, reações e o esforço normal das barras.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class LargeDisplacementBridgeTests : BridgeTestBase
{
    public LargeDisplacementBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>
    /// Balanço plano de 4 m em 8 barras com carga na ponta transversal e axial. A flecha chega a 27% do vão, onde a
    /// solução linear já erra muito (Bisshopp e Drucker, 1945, Quarterly of Applied Mathematics 3, p. 272: elástica do
    /// balanço com carga na ponta).
    /// </summary>
    [Fact]
    public async Task Balanco_plano_com_flecha_grande()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("perfil", 0.004, 2e-6);
        var nodes = Enumerable.Range(0, 9).Select(i => model.AddPlaneNode(i + 1, 0.5 * i, 0)).ToArray();
        for (var i = 0; i < 8; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, PendingFeaturesBridgeTests.Steel));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = model.AddLoadCase(new LoadCase("ponta").Add(new NodalLoad(nodes[8], Fx: -5, Fz: -20)));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new LargeDisplacementRequest(load, 20) }, tolerance: 1e-6);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.True(-reacao.Statics[0].Displacements[9].Uz > 0.8, "a flecha precisa ser grande para o teste ter sentido");
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// O galpão com os oito tirantes só de tração e o ELU 02 levado aos nós (a carga de barra do Reação fica na
    /// geometria inicial; a eleLoad do OpenSees acompanha a barra deformada). Mesma verificação do
    /// <see cref="TensionBracingBridgeTests"/>, agora pela análise da ponte.
    /// </summary>
    [Fact]
    public async Task Galpao_com_tirantes()
    {
        var shed = TensionBracingBridgeTests.Shed();
        var load = TensionBracingBridgeTests.NodalOnly(shed, TensionBracingBridgeTests.Elu02(shed, true).LoadCase);
        var (report, reacao, opensees) = await CompareAsync(shed, new EngineAnalysis[] { new LargeDisplacementRequest(load) }, tolerance: 1e-5);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        foreach (var id in Enumerable.Range(40, 8))
        {
            Assert.Equal(reacao.Statics[0].EndForces[id].FxJ, opensees.Results.Statics[0].EndForces[id].FxJ, 1e-3);
        }

        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }
}

/// <summary>Grandes deslocamentos: exportação e bloqueios, sem o OpenSees.</summary>
public class LargeDisplacementExportTests
{
    [Fact]
    public void Script_e_bloqueios()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("p", 0.004, 2e-6), PendingFeaturesBridgeTests.Steel));
        model.AddSupport(Support.Fixed(a));
        var load = model.AddLoadCase(new LoadCase("q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -1, -1)));
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(load) }).Supported);

        var nodal = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -1)));
        var analyses = new EngineAnalysis[] { new LargeDisplacementRequest(nodal) };
        var python = OpenSeesExporter.Export(model, analyses);
        Assert.True(python.Supported, string.Join(" | ", python.Blocking.Select(d => d.Message)));
        Assert.Contains("lambda: _grandes(0, \"P (grandes deslocamentos)\", 10, carga_0,", python.Script);
        Assert.False(OpenSeesExporter.Export(model, analyses, ScriptLanguage.Tcl).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(nodal, 0) }).Supported);
    }
}
