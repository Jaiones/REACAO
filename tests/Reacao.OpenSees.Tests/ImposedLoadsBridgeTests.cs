using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Momentos ao longo da barra, temperatura e variação de comprimento imposta (roteiro 7.3c): o OpenSees não tem
/// essas cargas no elemento; a ponte as leva aos nós pelas forças de engastamento perfeito e devolve essas forças
/// às pontas no resultado, como o Reação. Soluções fechadas da barra biengastada (Martha, Análise de Estruturas,
/// 2ª ed., cap. 4 e 9): a comparação é contra o motor do Reação, que usa as mesmas forças de engastamento.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ImposedLoadsBridgeTests : BridgeTestBase
{
    public ImposedLoadsBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>Pórtico plano com pilar engastado e viga rotulada e viga com mola de rotação: momentos, temperatura e alongamento.</summary>
    [Fact]
    public async Task Portico_plano()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 4);
        var n3 = model.AddPlaneNode(3, 6, 4.3);
        var n4 = model.AddPlaneNode(4, 6, 0);
        var n5 = model.AddPlaneNode(5, 11, 4.3);
        var column = model.AddMember(new Member(1, n1, n2, section, steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, steel) { ConnectionAtEnd = EndConnection.Pinned });
        var right = model.AddMember(new Member(3, n4, n3, section, steel));
        var second = model.AddMember(new Member(4, n3, n5, section, steel) { ConnectionAtStart = new EndConnection(My: 6000) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Pinned(n5));
        var load = model.AddLoadCase(new LoadCase("imposto", includeSelfWeight: true));
        load.Add(new MemberUniformLoad(second, LoadDirection.GlobalZ, -6))
            .Add(new MemberPointMoment(column, LoadDirection.LocalY, 12, 1.4))
            .Add(new MemberDistributedMoment(column, LoadDirection.GlobalY, 3, -5, 0.5, 3.2))
            .Add(new MemberTemperatureLoad(column, 25, GradientZ: 40, UniformAtEnd: 5))
            .Add(new MemberElongation(right, -0.004))
            .Add(new MemberPointMoment(second, LoadDirection.GlobalY, -9, 3.1))
            .Add(new MemberTemperatureLoad(second, -10, GradientZ: -30))
            .Add(new MemberDistributedMoment(beam, LoadDirection.LocalY, -4, 2))
            .Add(new MemberTemperatureLoad(beam, 8, GradientZ: 25));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-9);
    }

    /// <summary>
    /// Pórtico espacial: momentos nos dois planos e de torção, gradientes nos dois eixos locais, temperatura
    /// variável ao longo do eixo e alongamento, em barras contínuas e de seção alta (Timoshenko).
    /// </summary>
    [Fact]
    public async Task Portico_espacial()
    {
        var (model, load) = EndConnectionsBridgeTests.SpaceFrame(links: false);
        var column = model.Members.Single(m => m.Id == 1);
        var skew = model.Members.Single(m => m.Id == 2);
        var deep = model.Members.Single(m => m.Id == 4);
        var last = model.Members.Single(m => m.Id == 5);
        load.Add(new MemberPointMoment(column, LoadDirection.LocalY, 7, 1.1))
            .Add(new MemberPointMoment(column, LoadDirection.LocalZ, -4, 2.6))
            .Add(new MemberPointMoment(skew, LoadDirection.LocalX, 5, 1.8))
            .Add(new MemberDistributedMoment(skew, LoadDirection.GlobalX, 2, 6, 0.4, 4.0))
            .Add(new MemberDistributedMoment(deep, LoadDirection.LocalZ, -3, -3))
            .Add(new MemberTemperatureLoad(skew, 15, GradientY: 20, GradientZ: -35, UniformAtEnd: 30))
            .Add(new MemberTemperatureLoad(deep, 0, GradientY: -25, GradientZ: 50))
            .Add(new MemberElongation(last, 0.003));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-9);
    }

    /// <summary>Fora da estática de 1ª ordem as forças de engastamento não voltam às pontas: a exportação bloqueia.</summary>
    [Fact]
    public void So_na_estatica_de_primeira_ordem()
    {
        var (model, load) = EndConnectionsBridgeTests.PlaneFrame();
        load.Add(new MemberTemperatureLoad(model.Members.Single(m => m.Id == 1), 20));
        Assert.True(OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(load) }).Supported);
    }
}
