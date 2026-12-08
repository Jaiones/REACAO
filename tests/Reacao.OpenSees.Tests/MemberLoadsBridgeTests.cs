using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Cargas de barra linearmente variáveis (trapezoidal e triangular). O OpenSees 3.8 ignora os valores finais da
/// -beamUniform no espaço; a ponte manda a carga como três cargas concentradas nos pontos de Gauss do trecho. Na barra
/// elástica de Euler-Bernoulli as forças de engastamento são integrais da carga (linear) pelas funções de influência
/// (cúbicas): polinômio de grau 4, que a regra de Gauss-Legendre de 3 pontos integra exatamente (grau até 5). Nós e
/// esforços nas pontas coincidem com o Reação.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class MemberLoadsBridgeTests : BridgeTestBase
{
    public MemberLoadsBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>
    /// Pórtico espacial: viga com triangular na barra inteira, trapezoidal num trecho (eixo local) e projetada; pilar
    /// inclinado com trapezoidal horizontal; viga rotulada numa ponta com triangular parcial (vai com nó duplicado).
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) Frame()
    {
        var steel = PendingFeaturesBridgeTests.Steel;
        var section = PendingFeaturesBridgeTests.Profile;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.4, 0.3, 3);
        var n3 = model.AddNode(3, 5, 0.3, 3.6);
        var n4 = model.AddNode(4, 5, 0, 0);
        var n5 = model.AddNode(5, 5, 4, 3.6);
        var column = model.AddMember(new Member(1, n1, n2, section, steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, steel));
        model.AddMember(new Member(3, n4, n3, section, steel));
        var hinged = model.AddMember(new Member(4, n3, n5, section, steel) { ConnectionAtEnd = EndConnection.Pinned });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Pinned(n5));
        var load = new LoadCase("variáveis")
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, 0, -12))
            .Add(new MemberDistributedLoad(beam, LoadDirection.LocalY, 3, -5, 0.8, 4.1))
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -2, -4) { Projected = true })
            .Add(new MemberDistributedLoad(column, LoadDirection.GlobalX, 1.5, 6))
            .Add(new MemberDistributedLoad(hinged, LoadDirection.GlobalZ, -9, 0, 1.0, 3.2));
        model.AddLoadCase(load);
        return (model, load);
    }

    [Fact]
    public async Task Trapezoidal_e_triangular_em_1a_ordem()
    {
        var (model, load) = Frame();
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-9);
        Assert.False(report.IsEmpty);
    }

    [Fact]
    public void Trapezoidal_vai_como_cargas_nos_pontos_de_Gauss()
    {
        var (model, load) = Frame();
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.True(export.Supported, string.Join(" | ", export.Blocking.Select(d => d.Message)));
        Assert.Equal(3 * 5, export.Script!.Split("'-beamPoint'").Length - 1);
    }
}
