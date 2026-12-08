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

    /// <summary>
    /// Barra de Timoshenko e ligação semirrígida com carga concentrada, em trecho e trapezoidal. Os elementos do
    /// OpenSees não recebem essas cargas com exatidão; a ponte as manda como forças de engastamento (Timoshenko com
    /// molas de ponta) aos nós e as devolve às pontas. Nós e esforços nas pontas coincidem com o Reação.
    /// </summary>
    [Theory]
    [InlineData("timoshenko plano")]
    [InlineData("timoshenko espacial")]
    [InlineData("semirrígida plana")]
    [InlineData("semirrígida espacial")]
    public async Task Timoshenko_e_semirrigida_com_carga_concentrada_e_parcial(string caso)
    {
        var (model, load) = caso switch
        {
            "timoshenko plano" => DeepBeam(space: false),
            "timoshenko espacial" => DeepBeam(space: true),
            "semirrígida plana" => SemiRigid(space: false),
            _ => SemiRigid(space: true),
        };
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-9);
        Assert.False(report.IsEmpty);
    }

    /// <summary>Na 2ª ordem a carga nodal equivalente perderia o efeito da carga na barra: segue bloqueada.</summary>
    [Fact]
    public void Timoshenko_com_carga_concentrada_em_2a_ordem_bloqueia()
    {
        var (model, load) = DeepBeam(space: true);
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) });
        Assert.Contains(export.Blocking, d => (string?)d["recurso"] == "carga concentrada em barra com deformação por cortante, em 2ª ordem ou flambagem (caso \"cargas\")");
    }

    internal static (StructuralModel, LoadCase) DeepBeam(bool space)
    {
        var concrete = new Material("concreto", 2.5e7, 25, 1.04e7);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        Node N(int id, double x, double y, double z) => space ? model.AddNode(id, x, y, z) : model.AddPlaneNode(id, x, z);
        var n1 = N(1, 0, 0, 0);
        var n2 = N(2, 2.5, 0.6, 0.4);
        var n3 = N(3, 5.0, 0.6, 0.4);
        var section = space ? new Section("bloco", 0.12, 3.6e-3, 4.0e-4, 1.2e-3, 0.10, 0.09) : Section.Plane("viga alta", 0.12, 3.6e-3, 0.10);
        var b1 = model.AddMember(new Member(1, n1, n2, section, concrete) { RollAngle = space ? -0.4 : 0 });
        var b2 = model.AddMember(new Member(2, n2, n3, section, concrete));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(space ? Support.Pinned(n3) : Support.RollerZ(n3));
        var load = new LoadCase("cargas", includeSelfWeight: true)
            .Add(new MemberPointLoad(b1, LoadDirection.GlobalZ, -150, 0.9))
            .Add(new MemberPointLoad(b1, LoadDirection.LocalX, 40, 1.7))
            .Add(new MemberDistributedLoad(b1, LoadDirection.LocalZ, -30, -70, 0.4, 2.2))
            .Add(new MemberDistributedLoad(b2, LoadDirection.GlobalZ, -20, -60, 0.5, 2.0))
            .Add(new MemberPointLoad(b2, LoadDirection.GlobalZ, -90, 1.1));
        if (space)
        {
            load.Add(new MemberPointLoad(b1, LoadDirection.LocalY, 55, 1.3));
        }

        model.AddLoadCase(load);
        return (model, load);
    }

    internal static (StructuralModel, LoadCase) SemiRigid(bool space)
    {
        var steel = PendingFeaturesBridgeTests.Steel;
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        Node N(int id, double x, double y, double z) => space ? model.AddNode(id, x, y, z) : model.AddPlaneNode(id, x, z);
        var n1 = N(1, 0, 0, 0);
        var n2 = N(2, 0, 0, 3.5);
        var n3 = N(3, 4, space ? 3 : 0, 4.5);
        var n4 = N(4, 4, space ? 3 : 0, 0);
        var section = space ? PendingFeaturesBridgeTests.Profile : Section.Plane("perfil", 0.008, 1.2e-4);
        model.AddMember(new Member(1, n1, n2, section, steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, steel)
        {
            RollAngle = space ? 0.3 : 0,
            ConnectionAtStart = space ? new EndConnection(My: 7000, Mz: 1500) : new EndConnection(My: 9000),
            ConnectionAtEnd = space ? new EndConnection(Mz: 3000) : new EndConnection(My: 2500),
        });
        model.AddMember(new Member(3, n4, n3, section, steel) { ConnectionAtStart = new EndConnection(My: 40000) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var load = new LoadCase("cargas", includeSelfWeight: true)
            .Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -35, 1.6))
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -6, -14, 0.8, 3.9))
            .Add(new MemberDistributedLoad(beam, space ? LoadDirection.LocalY : LoadDirection.LocalZ, 2, 2, 1.0, 2.5))
            .Add(new MemberPointLoad(beam, LoadDirection.LocalX, 12, 2.2));
        model.AddLoadCase(load);
        return (model, load);
    }
}
