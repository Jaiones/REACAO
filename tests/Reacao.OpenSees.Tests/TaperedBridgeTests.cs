using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Barra de seção variável e empenamento impedido. A barra variável vai como forceBeamColumn com integração
/// UserDefined: uma seção elástica em cada ponto de integração do Reação (16 subtrechos × Gauss de 5 pontos por trecho
/// entre seções), com as rigidezes da lei de inércia dele; o elemento integra a mesma flexibilidade com os mesmos pesos.
/// O empenamento impedido entra como no Reação: G·J multiplicado pelo fator da torção de Vlasov.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TaperedBridgeTests : BridgeTestBase
{
    public TaperedBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static readonly Material Steel = PendingFeaturesBridgeTests.Steel;

    /// <summary>
    /// Pórtico espacial de alma variável: pilar com altura variável (raiz quadrada de I linear), viga com mísulas nas
    /// pontas e trecho prismático no meio (seções intermediárias, raiz cúbica de I linear), e cortante na viga. Cargas
    /// na viga: uniformes, concentrada e trapezoidal em trecho (forças de engastamento pela quadratura do Reação).
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) Frame(bool hinge = false)
    {
        var model = new StructuralModel();
        var deep = new Section("alta", 0.012, 4.0e-4, 2.0e-5, 4.0e-7, 0.006, 0.004);
        var shallow = new Section("baixa", 0.008, 1.2e-4, 1.6e-5, 3.0e-7, 0.004, 0.003);
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.3, 0.2, 5);
        var n3 = model.AddNode(3, 9, 0.2, 5.6);
        var n4 = model.AddNode(4, 9, 0, 0);
        model.AddMember(new Member(1, n1, n2, shallow, Steel) { SectionAtEnd = deep, InertiaVariation = InertiaVariation.Parabolic });
        var beam = model.AddMember(new Member(2, n2, n3, deep, Steel)
        {
            RollAngle = 0.2,
            SectionStations = new[] { new SectionStation(1.8, shallow), new SectionStation(7.0, shallow) },
            InertiaVariation = InertiaVariation.Cubic,
            ConnectionAtEnd = hinge ? EndConnection.Pinned : EndConnection.Rigid,
        });
        model.AddMember(new Member(3, n4, n3, PendingFeaturesBridgeTests.Profile, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var load = new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -12))
            .Add(new MemberUniformLoad(beam, LoadDirection.LocalY, 3))
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -25, 2.6))
            .Add(new MemberDistributedLoad(beam, LoadDirection.LocalZ, -4, -9, 1.0, 5.5))
            .Add(new NodalLoad(n2, Fx: 15, Fy: -6, Mz: 4));
        model.AddLoadCase(load);
        return (model, load);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Portico_de_secao_variavel(bool hinge)
    {
        var (model, load) = Frame(hinge);
        var analyses = new List<EngineAnalysis> { new StaticAnalysis(load) };
        if (!hinge)
        {
            analyses.Add(new ModalRequest(3, new ModalOptions { Mass = MassFormulation.Lumped }));
        }

        var report = await AssertAgreesAsync(model, analyses, tolerance: hinge ? 5e-8 : 1e-9);
        Assert.False(report.IsEmpty);
    }

    /// <summary>Viga em balanço de perfil I com empenamento impedido no engaste e torção na ponta.</summary>
    [Theory]
    [InlineData(WarpingRestraint.Start)]
    [InlineData(WarpingRestraint.Both)]
    public async Task Empenamento_impedido(WarpingRestraint restraint)
    {
        var model = new StructuralModel();
        var section = new Section("I", 0.008, 1.2e-4, 4.0e-6, 3.0e-7, WarpingConstant: 6.0e-8);
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 3.0, 0.4, 0.2);
        var n3 = model.AddNode(3, 6.0, 0.4, 0.2);
        model.AddMember(new Member(1, n1, n2, section, Steel) { WarpingRestraint = restraint });
        model.AddMember(new Member(2, n2, n3, section, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n3));
        var load = model.AddLoadCase(new LoadCase("torção").Add(new NodalLoad(n2, Mx: 2.0, Fz: -5)));
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.False(report.IsEmpty);
    }
}
