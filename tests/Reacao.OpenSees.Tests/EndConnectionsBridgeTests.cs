using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Ligações de ponta além da flexão: liberação ou mola de força normal, cortante ou torção, rótula e mola na mesma
/// barra e rótula ou mola na barra de Timoshenko. A ponta vai para um nó duplicado, preso ao nó do modelo por
/// equalDOF nos ternos todos rígidos e por um zeroLength nos eixos locais da barra nos outros graus (mola do Reação,
/// penalidade no grau rígido, nada no grau liberado). A penalidade (10⁶ × a maior rigidez de referência) deixa
/// diferenças abaixo de 2·10⁻⁸ na estática e na modal.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class EndConnectionsBridgeTests : BridgeTestBase
{
    public EndConnectionsBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static readonly Material Steel = PendingFeaturesBridgeTests.Steel;

    /// <summary>Pórtico plano: viga com força normal liberada numa ponta e mola de cortante na outra; viga com rótula e mola.</summary>
    internal static (StructuralModel Model, LoadCase Load) PlaneFrame()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 4);
        var n3 = model.AddPlaneNode(3, 6, 4.3);
        var n4 = model.AddPlaneNode(4, 6, 0);
        var n5 = model.AddPlaneNode(5, 11, 4.3);
        model.AddMember(new Member(1, n1, n2, section, Steel));
        var beam = model.AddMember(new Member(2, n2, n3, section, Steel)
        {
            ConnectionAtStart = new EndConnection(Fx: 0),
            ConnectionAtEnd = new EndConnection(Fz: 2.0e4),
        });
        model.AddMember(new Member(3, n4, n3, section, Steel));
        var second = model.AddMember(new Member(4, n3, n5, section, Steel)
        {
            ConnectionAtStart = new EndConnection(My: 6000),
            ConnectionAtEnd = EndConnection.Pinned,
        });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Pinned(n5));
        var load = new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -15))
            .Add(new MemberPointLoad(second, LoadDirection.GlobalZ, -40, 2.0))
            .Add(new NodalLoad(n2, Fx: 20));
        model.AddLoadCase(load);
        return (model, load);
    }

    /// <summary>
    /// Pórtico espacial: barra inclinada com giro de seção, torção liberada no início, mola de Vy e rótula de My com
    /// mola de Mz no fim; barra de Timoshenko com rótula.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) SpaceFrame(bool shearSpring = true, bool deepBlock = true, bool links = true)
    {
        var model = new StructuralModel();
        var profile = PendingFeaturesBridgeTests.Profile;
        var block = new Section("bloco", 0.03, 2.5e-4, 1.2e-4, 1.5e-4, 0.025, 0.025);
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3.5);
        var n3 = model.AddNode(3, 4, 3, 4.5);
        var n4 = model.AddNode(4, 4, 3, 0);
        var n5 = model.AddNode(5, 8, 3, 4.5);
        var n6 = model.AddNode(6, 8, 3, 0);
        model.AddMember(new Member(1, n1, n2, profile, Steel));
        var skew = model.AddMember(new Member(2, n2, n3, profile, Steel)
        {
            RollAngle = 0.3,
            ConnectionAtStart = links ? new EndConnection(Mx: 0) : EndConnection.Rigid,
            ConnectionAtEnd = links ? new EndConnection(Fy: shearSpring ? 3.0e4 : double.PositiveInfinity, My: 0, Mz: 2500) : EndConnection.Rigid,
        });
        model.AddMember(new Member(3, n4, n3, profile, Steel));
        var deep = model.AddMember(new Member(4, n3, n5, deepBlock ? block : profile, Steel) { ConnectionAtEnd = links ? EndConnection.Pinned : EndConnection.Rigid });
        model.AddMember(new Member(5, n6, n5, profile, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        model.AddSupport(Support.Fixed(n6));
        var load = new LoadCase("q", includeSelfWeight: true)
            .Add(new MemberUniformLoad(skew, LoadDirection.GlobalZ, -10))
            .Add(new MemberPointLoad(skew, LoadDirection.LocalY, 6, 2.0))
            .Add(new MemberDistributedLoad(deep, LoadDirection.GlobalZ, -8, -20, 0.5, 3.5))
            .Add(new NodalLoad(n3, Fx: 8, Fy: -5, Mz: 3));
        model.AddLoadCase(load);
        return (model, load);
    }

    [Fact]
    public async Task Ligacoes_no_plano()
    {
        var (model, load) = PlaneFrame();
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 5e-8);
        Assert.False(report.IsEmpty);
    }

    [Fact]
    public async Task Ligacoes_no_espaco_com_modal()
    {
        var (model, load) = SpaceFrame();
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 5e-8);
        Assert.False(report.IsEmpty);

        // Sem a mola de cortante (só rotações soltas ou com mola), a modal também passa.
        var (rotations, load2) = SpaceFrame(shearSpring: false);
        var lumped = new ModalOptions { Mass = MassFormulation.Lumped };
        await AssertAgreesAsync(rotations, new EngineAnalysis[] { new StaticAnalysis(load2), new ModalRequest(4, lumped) }, tolerance: 5e-8);
    }

    [Fact]
    public void Estacas_em_grupo_bloqueiam()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 3, 0, 0));
        model.AddMember(new Member(1, a, b, new Section("viga", 0.1, 1e-3, 1e-3, 1e-3), Steel));
        foreach (var n in new[] { a, b }) model.AddSupport(new Support(n, [true, true, false, true, false, true], [0, 0, 1e5, 0, 0, 0]));
        var load = model.AddLoadCase(new LoadCase("Q"));
        model.PileGroups = [new PileGroup(1, [1, 2], 0.8, 17.5, 0.78)];
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.Contains(export.Blocking, d => (string?)d["recurso"] == "estacas em grupo");
    }

    [Fact]
    public void Liberacao_de_translacao_com_modal_bloqueia()
    {
        var (model, load) = PlaneFrame();
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(2) });
        Assert.Contains(export.Blocking, d => (string?)d["recurso"] == "liberação ou mola de força normal ou cortante com análise modal");
        Assert.Contains("'zeroLength'", OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }).Script);
    }
}
