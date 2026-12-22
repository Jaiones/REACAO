using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Histórico no tempo pela ponte (roteiro 7.3a): integração direta de Newmark com aceleração média constante
/// (γ = 1/2, β = 1/4; Newmark, 1959; Chopra, Dynamics of Structures, cap. 5) e amortecimento de Rayleigh nos dois
/// motores. Compara o maior valor absoluto no tempo de cada deslocamento, reação e esforço nas pontas.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TimeHistoryBridgeTests : BridgeTestBase
{
    public TimeHistoryBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>Senoide de 2 Hz que parte de zero, 1 s de registro, 2 s de análise (vibração livre depois do registro).</summary>
    internal static TimeFunction Sine()
    {
        const double dt = 0.01;
        return TimeFunction.Uniform(dt, Enumerable.Range(0, 101).Select(i => 2.0 * Math.Sin(2 * Math.PI * 2 * i * dt)).ToArray());
    }

    /// <summary>Pórtico plano de 3 andares com aceleração da base em X e Rayleigh nas duas parcelas.</summary>
    [Fact]
    public async Task Portico_plano_com_aceleracao_da_base()
    {
        var options = new TimeHistoryOptions
        {
            TimeStep = 0.005,
            Duration = 2.0,
            GroundAcceleration = Sine(),
            GroundDirection = GroundDirection.X,
            MassProportional = 0.3,
            StiffnessProportional = 0.002,
        };
        var report = await AssertAgreesAsync(SpectrumBridgeTests.PlaneFrame(), new EngineAnalysis[] { new TimeHistoryRequest(options, new ModalOptions { Mass = MassFormulation.Lumped }) }, tolerance: 1e-8);
        Assert.Contains(report.Summaries, s => s.Analysis == "Histórico no tempo" && s.Quantity == ComparedQuantity.EndMoment);
    }

    /// <summary>
    /// Pórtico espacial com massa concentrada e um caso de carga (nodal e uniforme na barra) em rampa até 0,5 s e
    /// constante depois, sem amortecimento.
    /// </summary>
    [Fact]
    public async Task Portico_espacial_com_carga_em_rampa()
    {
        var model = SpaceFrame(out var beam, out var tip);
        var load = new LoadCase("dinâmica")
            .Add(new NodalLoad(tip, Fx: 3, Fz: -2))
            .Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -4, -4));
        model.AddLoadCase(load);
        var options = new TimeHistoryOptions
        {
            TimeStep = 0.01,
            Duration = 1.5,
            Load = load,
            LoadFunction = new TimeFunction(new[] { 0.0, 0.5, 1.5 }, new[] { 0.0, 1.0, 1.0 }),
        };
        await AssertAgreesAsync(model, new EngineAnalysis[] { new TimeHistoryRequest(options, new ModalOptions { Mass = MassFormulation.Lumped }) }, tolerance: 1e-8);
    }

    /// <summary>
    /// Cargas que vão aos nós pelas forças de engastamento (Timoshenko, ligação semirrígida e seção variável): elas
    /// voltam às pontas multiplicadas pela função do tempo.
    /// </summary>
    [Theory]
    [InlineData("timoshenko")]
    [InlineData("semirrígida")]
    [InlineData("seção variável")]
    public async Task Cargas_pelas_forcas_de_engastamento(string name)
    {
        var (model, load) = name switch
        {
            "timoshenko" => MemberLoadsBridgeTests.DeepBeam(space: true),
            "semirrígida" => MemberLoadsBridgeTests.SemiRigid(space: true),
            _ => TaperedBridgeTests.Frame(),
        };
        await AssertAgreesAsync(model, new EngineAnalysis[] { Ramp(load) }, tolerance: 1e-7);
    }

    /// <summary>
    /// Nó mestre com apoio em parte dos graus que os dependentes usam: com restrições por transformação o OpenSees 3.8
    /// acumula errado o deslocamento do mestre nas análises de vários passos. A ponte leva esses modelos com
    /// multiplicadores de Lagrange, no histórico e nos grandes deslocamentos.
    /// </summary>
    [Theory]
    [InlineData("corpo rígido")]
    [InlineData("graus iguais")]
    public async Task No_mestre_com_apoio_parcial(string name)
    {
        var (model, load) = PartialMaster(name == "corpo rígido");
        await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), Ramp(load) }, tolerance: 1e-7);
        if (name == "graus iguais")
        {
            await AssertAgreesAsync(model, new EngineAnalysis[] { new LargeDisplacementRequest(load, 10) }, tolerance: 1e-5);
        }
    }

    /// <summary>Dois pilares cujos topos seguem um nó que não anda em Y nem gira em torno de X e Z.</summary>
    internal static (StructuralModel Model, LoadCase Load) PartialMaster(bool rigid)
    {
        var section = new Section("tubo", 0.008, 1.0e-4, 1.0e-4, 2.0e-4);
        var steel = PendingFeaturesBridgeTests.Steel;
        var model = new StructuralModel();
        var feet = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0) };
        var top = model.AddNode(3, 0, 0, 3);
        var second = model.AddNode(4, 4, 0, rigid ? 3.2 : 3);
        model.AddMember(new Member(1, feet[0], top, section, steel));
        model.AddMember(new Member(2, feet[1], second, section, steel));
        model.AddSupport(Support.Fixed(feet[0]));
        model.AddSupport(Support.Fixed(feet[1]));
        model.AddSupport(new Support(top, new[] { false, true, false, true, false, true }));
        if (rigid)
        {
            model.AddRigidBody("bloco", top, second);
        }
        else
        {
            model.AddEqualConstraint("topos", new[] { true, true, false, false, false, false }, top, second);
        }

        var load = model.AddLoadCase(new LoadCase("dinâmica").Add(new NodalLoad(top, Fx: 30, Fz: -20)).Add(new NodalLoad(second, Fz: -20)));
        return (model, load);
    }

    /// <summary>O caso de carga em rampa até 0,4 s, com descarga até a metade em 0,8 s.</summary>
    internal static TimeHistoryRequest Ramp(LoadCase load) => new(
        new TimeHistoryOptions { TimeStep = 0.01, Duration = 0.8, Load = load, LoadFunction = new TimeFunction(new[] { 0.0, 0.4, 0.8 }, new[] { 0.0, 1.0, 0.5 }) },
        new ModalOptions { Mass = MassFormulation.Lumped });

    internal static StructuralModel SpaceFrame(out Member beam, out Node tip)
    {
        var section = new Section("tubo", 0.008, 1.0e-4, 1.0e-4, 2.0e-4);
        var steel = PendingFeaturesBridgeTests.Steel;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.4, 0.2, 3.4);
        var n3 = model.AddNode(3, 5, 1, 4.0);
        var n4 = model.AddNode(4, 5, 1, 0);
        tip = model.AddNode(5, 5, 4.5, 4.0);
        model.AddMember(new Member(1, n1, n2, section, steel) { RollAngle = 0.5 });
        beam = model.AddMember(new Member(2, n2, n3, section, steel) { RollAngle = -0.2 });
        model.AddMember(new Member(3, n4, n3, section, steel));
        model.AddMember(new Member(4, n3, tip, section, steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        return model;
    }
}

/// <summary>Histórico no tempo: exportação e bloqueios, sem o OpenSees.</summary>
public class TimeHistoryExportTests
{
    [Fact]
    public void Script_e_bloqueios()
    {
        var model = SpectrumBridgeTests.PlaneFrame();
        var ok = new TimeHistoryOptions { TimeStep = 0.01, Duration = 1.0, GroundAcceleration = TimeHistoryBridgeTests.Sine() };
        var lumped = new ModalOptions { Mass = MassFormulation.Lumped };
        var python = OpenSeesExporter.Export(model, new EngineAnalysis[] { new TimeHistoryRequest(ok, lumped) });
        Assert.True(python.Supported, string.Join(" | ", python.Blocking.Select(d => d.Message)));
        Assert.Contains("lambda: _historico(0, \"Histórico no tempo\", massas_0, None, (), None, ([0.0, 0.01,", python.Script);
        Assert.Contains(", 1.0, 1.00000001], [", python.Script);
        Assert.Contains("]), 1, 0.01, 100, 0.0, 0.0),", python.Script);
        Assert.DoesNotContain("'-mass'", python.Script!.Split("def massas_0")[0].Split("def modelo")[1]);

        var tcl = OpenSeesExporter.Export(model, new EngineAnalysis[] { new TimeHistoryRequest(ok, lumped) }, ScriptLanguage.Tcl);
        Assert.True(tcl.Supported);
        Assert.Contains("lappend ANALISES [list historico 0 \"Histórico no tempo\" massas_0 {} {} {} {{0.0 0.01 ", tcl.Script);

        // Massa consistente das barras (o padrão da modal): bloqueia.
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new TimeHistoryRequest(ok) }).Supported);

        // Degrau em t = 0 (aceleração inicial diferente de zero) e duração que não é múltipla do passo.
        var step = ok with { GroundAcceleration = new TimeFunction(new[] { 0.0, 1.0 }, new[] { 1.0, 1.0 }) };
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new TimeHistoryRequest(step, lumped) }).Supported);
        var odd = ok with { Duration = 1.005 };
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new TimeHistoryRequest(odd, lumped) }).Supported);
    }
}
