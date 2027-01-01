using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// O caminho do executável do OpenSees (Tcl): o mesmo modelo exportado em Tcl e em Python tem de dar os mesmos
/// resultados, e o Tcl tem de coincidir com o Reação onde o Python coincide. Rodam com o executável indicado em
/// REACAO_OPENSEES_TCL ou, na falta dele, com o executável simulado de Tcl/opensees_tcl.py (interpretador Tcl de
/// verdade com os comandos ligados ao OpenSeesPy, indicado por REACAO_OPENSEES_TCL_PYTHON). Ficam todos nesta classe
/// porque um deles muda uma variável de ambiente do processo.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TclBridgeTests : BridgeTestBase
{
    public TclBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>Pilar em balanço de 4 barras, com carga no topo: flambagem e estática.</summary>
    private static (StructuralModel Model, LoadCase Load) Column()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("pilar", 0.01, 1e-4);
        var material = PendingFeaturesBridgeTests.Steel;
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddPlaneNode(i + 1, 0, i * 1.0)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fx: 0.5, Fz: -10)));
        return (model, load);
    }

    public static TheoryData<string> Models => new() { "rótula", "apoio inclinado", "um sentido", "flambagem", "placa", "chapa dobrada", "sólidos", "tirantes", "cargas na barra", "seção variável", "espectro", "histórico pela base", "histórico com carga", "grandes deslocamentos", "base elástica", "radier", "2ª ordem com cortante", "parede", "histórico com engastamento", "nó mestre com apoio parcial", "dinâmica com tirantes", "cabos", "estaca comprimida", "casca com corpo rígido", "flambagem com tirantes", "laje em grandes deslocamentos" };

    private static (StructuralModel Model, EngineAnalysis[] Analyses) Case(string name)
    {
        var lumped = new ModalOptions { Mass = MassFormulation.Lumped };
        switch (name)
        {
            case "rótula":
            {
                var (m, l) = PendingFeaturesBridgeTests.HingedPlane();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l) });
            }

            case "apoio inclinado":
            {
                var (m, l, s) = PendingFeaturesBridgeTests.InclinedPlane();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new StaticAnalysis(s) });
            }

            case "laje em grandes deslocamentos":
            {
                var (m, load) = PlatesBridgeTests.Floor(p => p with { Thickness = 0.06 });
                return (m, new EngineAnalysis[] { new LargeDisplacementRequest(load, 4) });
            }

            case "flambagem com tirantes":
            {
                var m = ExampleModelsBridgeTests.Example("galpao-20x18");
                return (m, ExampleModelsBridgeTests.Ultimate(m).Take(2).Select(c => (EngineAnalysis)new BucklingRequest(c, 2)).ToArray());
            }

            case "um sentido":
            {
                var (m, l) = PendingFeaturesBridgeTests.Braced();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l) });
            }

            case "flambagem":
            {
                var (m, l) = Column();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new BucklingRequest(l, 2), new ModalRequest(2, lumped) });
            }

            case "placa":
            {
                var (m, l) = PendingFeaturesBridgeTests.FlatPlate();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new ModalRequest(3, lumped) });
            }

            case "chapa dobrada":
            {
                var (m, l) = PendingFeaturesBridgeTests.FoldedPlate();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new ModalRequest(3, lumped) });
            }

            case "cargas na barra":
            {
                // Forças de engastamento da barra de Timoshenko (concentrada, em trecho e trapezoidal).
                var (m, l) = MemberLoadsBridgeTests.DeepBeam(space: true);
                return (m, new EngineAnalysis[] { new StaticAnalysis(l) });
            }

            case "seção variável":
            {
                // Cadeia de elementos formulados em forças e barra em cadeia na tabela de resultados.
                var (m, l) = TaperedBridgeTests.Frame(hinge: true);
                return (m, new EngineAnalysis[] { new StaticAnalysis(l) });
            }

            case "espectro":
                return (SpectrumBridgeTests.PlaneFrame(), new EngineAnalysis[] { new SpectrumRequest(4, SpectrumBridgeTests.Spectrum, GroundDirection.X, Options: lumped) });

            case "histórico pela base":
            {
                var options = new TimeHistoryOptions { TimeStep = 0.01, Duration = 1.5, GroundAcceleration = TimeHistoryBridgeTests.Sine(), MassProportional = 0.3, StiffnessProportional = 0.002 };
                return (SpectrumBridgeTests.PlaneFrame(), new EngineAnalysis[] { new TimeHistoryRequest(options, lumped) });
            }

            case "histórico com carga":
            {
                var m = TimeHistoryBridgeTests.SpaceFrame(out var beam, out var tip);
                var l = m.AddLoadCase(new LoadCase("dinâmica").Add(new NodalLoad(tip, Fx: 3, Fz: -2)).Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -4, -4)));
                var options = new TimeHistoryOptions { TimeStep = 0.01, Duration = 1.0, Load = l, LoadFunction = new TimeFunction(new[] { 0.0, 0.5, 1.0 }, new[] { 0.0, 1.0, 1.0 }) };
                return (m, new EngineAnalysis[] { new TimeHistoryRequest(options, lumped) });
            }

            case "nó mestre com apoio parcial":
            {
                var (m, l) = TimeHistoryBridgeTests.PartialMaster(rigid: true);
                return (m, new EngineAnalysis[] { TimeHistoryBridgeTests.Ramp(l) });
            }

            case "histórico com engastamento":
            {
                var (m, l) = MemberLoadsBridgeTests.DeepBeam(space: true);
                return (m, new EngineAnalysis[] { TimeHistoryBridgeTests.Ramp(l) });
            }

            case "dinâmica com tirantes":
            {
                var m = TensionBracingBridgeTests.Shed();
                return (m, TensionBracingBridgeTests.DynamicAnalyses(TensionBracingBridgeTests.Elu02(m, false).LoadCase));
            }

            case "grandes deslocamentos":
            {
                // Galpão com tirantes: barras corrotacionais, corotTruss bilinear e cargas de barra levadas aos nós.
                var m = TensionBracingBridgeTests.Shed();
                return (m, new EngineAnalysis[] { new LargeDisplacementRequest(TensionBracingBridgeTests.HalfElu02(m)) });
            }

            case "cabos":
            {
                var (m, r) = CableBridgeTests.GuyedMast();
                return (m, new EngineAnalysis[] { r });
            }

            case "casca com corpo rígido":
            {
                var (m, l) = PlatesBridgeTests.RigidHead();
                return (m, new EngineAnalysis[] { new BucklingRequest(l, 3) });
            }

            case "estaca comprimida":
            {
                var (m, l) = UnblockedBridgeTests.CompressedPile(1);
                return (m, new EngineAnalysis[] { new StaticAnalysis(l, SecondOrder: true), new BucklingRequest(l, 2) });
            }

            case "base elástica":
            {
                var m = StructuralModel.Plane();
                var beam = m.AddMember(new Member(1, m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, 5, 0), Section.Plane("viga", 0.12, 1.6e-3), PendingFeaturesBridgeTests.Steel) { Foundation = new ElasticFoundation(Kz: 5000, KzEnd: 9000, Kx: 800) });
                m.AddSupport(Support.RollerX(beam.Start));
                var l = m.AddLoadCase(new LoadCase("q").Add(new MemberDistributedLoad(beam, LoadDirection.GlobalZ, -10, -10)).Add(new NodalLoad(beam.Start, Fx: 5, Fz: -40)));
                return (m, new EngineAnalysis[] { new StaticAnalysis(l) });
            }

            case "radier":
            {
                var (m, l) = PendingFeaturesBridgeTests.RaftOnSoil();
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new ModalRequest(3, lumped) });
            }

            case "2ª ordem com cortante":
            {
                var m = new StructuralModel();
                var steel = new Material("aço", 2e8, 78.5, 7.7e7);
                var section = new Section("s", 0.01, 1e-4, 6e-5, 2e-4, 0.004, 0.005);
                var beam = new Section("v", 0.01, 1e-4, 6e-5, 2e-4);
                Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 0, 0, 4), c = m.AddNode(3, 6, 1, 4), d = m.AddNode(4, 6, 1, 0);
                m.AddMember(new Member(1, a, b, section, steel));
                var top = m.AddMember(new Member(2, b, c, beam, steel));
                m.AddMember(new Member(3, d, c, section, steel));
                m.AddSupport(Support.Fixed(a));
                m.AddSupport(Support.Fixed(d));
                var l = m.AddLoadCase(new LoadCase("q", includeSelfWeight: true).Add(new MemberUniformLoad(top, LoadDirection.GlobalZ, -60)).Add(new NodalLoad(b, Fx: 10, Fy: 4, Fz: -500)));
                return (m, new EngineAnalysis[] { new StaticAnalysis(l, SecondOrder: true), new BucklingRequest(l, 3) });
            }

            case "parede":
            {
                var (m, l) = PendingFeaturesBridgeTests.Wall(2);
                return (m, new EngineAnalysis[] { new StaticAnalysis(l, SecondOrder: true), new BucklingRequest(l, 3) });
            }

            case "tirantes":
            {
                var m = TensionBracingBridgeTests.Shed();
                var c = LoadCase.FromCombination(m.Combinations.Single(x => x.Name.StartsWith("ELU 02", StringComparison.Ordinal)));
                return (m, new EngineAnalysis[] { new StaticAnalysis(c), new StaticAnalysis(c, SecondOrder: true) });
            }

            default:
            {
                var (m, l) = PendingFeaturesBridgeTests.SolidBlock(quadratic: false);
                return (m, new EngineAnalysis[] { new StaticAnalysis(l), new ModalRequest(3, lumped) });
            }
        }
    }

    /// <summary>
    /// O mesmo modelo pelo Tcl e pelo Python: resultados iguais até o arredondamento da escrita dos números. O OpenSees.exe
    /// oficial (3.8.0) escreve a matriz da flambagem com 10 decimais, e os fatores saem com até 3,5·10⁻⁵ de diferença.
    /// </summary>
    [Theory]
    [MemberData(nameof(Models))]
    public async Task Tcl_e_Python_dao_o_mesmo_resultado(string name)
    {
        var tcl = OpenSeesAvailability.RequireTcl();
        var python = OpenSeesAvailability.Require();
        var (model, analyses) = Case(name);
        var byTcl = await OpenSeesBridge.RunAsync(model, analyses, tcl, cancellationToken: Token);
        var byPython = await OpenSeesBridge.RunAsync(model, analyses, python, cancellationToken: Token);
        Assert.Equal(ScriptLanguage.Tcl, byTcl.Export.Language);
        Assert.True(byTcl.Run!.Succeeded);
        Assert.Contains("ops.", byPython.Export.Script);
        Assert.DoesNotContain("ops.", byTcl.Export.Script);
        Assert.DoesNotContain(byTcl.Results.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.ResultInvalid or BridgeDiagnostics.ProcessFailed);
        Assert.DoesNotContain(byTcl.Results.Diagnostics, d => d.Code == BridgeDiagnostics.ReducedPrecision);

        var report = EngineComparer.Compare(byPython.Results, byTcl.Results, new ComparisonOptions
        {
            RelativeTolerance = 1e-10,
            Tolerances = new Dictionary<ComparedQuantity, double> { [ComparedQuantity.BucklingFactor] = OpenSeesAvailability.OfficialTcl ? 1e-4 : 1e-10 },
        });
        Print(report);
        Assert.False(report.IsEmpty);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code == BridgeDiagnostics.NotCompared);

        // 1e-9 kN ou m: grandezas nulas (escala só de arredondamento) não têm diferença relativa.
        var wrong = report.Items.Where(i => !i.WithinTolerance && i.AbsoluteDifference > 1e-9).ToList();
        Assert.True(wrong.Count == 0, string.Join(" | ", wrong.Take(4).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G12} × {i.Other:G12}")));
    }

    /// <summary>Pelo Tcl, as análises coincidem com o Reação.</summary>
    [Theory]
    [InlineData("rótula", 1e-9)]
    [InlineData("apoio inclinado", 1e-8)]
    [InlineData("sólidos", 1e-9)]
    [InlineData("espectro", 1e-9)]
    [InlineData("histórico pela base", 1e-8)]
    [InlineData("histórico com carga", 1e-8)]
    [InlineData("grandes deslocamentos", 1e-4)]
    public async Task Tcl_coincide_com_o_Reacao(string name, double tolerance)
    {
        var tcl = OpenSeesAvailability.RequireTcl();
        var (model, analyses) = Case(name);
        var (report, _, opensees) = await OpenSeesBridge.CompareAsync(model, analyses, tcl, new ComparisonOptions { RelativeTolerance = tolerance }, cancellationToken: Token);
        Print(report);
        Assert.Equal(ScriptLanguage.Tcl, opensees.Export.Language);
        Assert.Contains("executável Tcl", report.Other.ToString());
        Assert.True(report.Agrees, string.Join(" | ", report.LargestDeviations.Take(4).Select(i => $"{i.Analysis}: {i.Location} {i.Reference:G9} × {i.Other:G9}")));
    }

    /// <summary>
    /// Executável que não devolve as matrizes pelo printA -ret (versões antigas): a flambagem sai das matrizes gravadas
    /// em arquivo, com aviso de precisão reduzida. Com poucos algarismos a diferença K + Kg − K só se salva com o mesmo
    /// elemento nas duas matrizes, então esse caminho usa a Kg só da corda: os fatores ficam um pouco acima dos do
    /// Python, que usa a Kg consistente.
    /// </summary>
    [Fact]
    public async Task Flambagem_sem_printA_ret_avisa_precisao_reduzida()
    {
        var tcl = OpenSeesAvailability.RequireTcl();
        Assert.SkipWhen(OpenSeesAvailability.OfficialTcl, "Só o executável simulado sabe fingir a versão antiga; o oficial tem printA -ret.");
        var python = OpenSeesAvailability.Require();
        var (model, analyses) = Case("flambagem");
        var byPython = await OpenSeesBridge.RunAsync(model, analyses, python, cancellationToken: Token);
        BridgeRun byTcl;
        Environment.SetEnvironmentVariable("REACAO_TCL_SEM_RET", "1");
        try
        {
            byTcl = await OpenSeesBridge.RunAsync(model, analyses, tcl, cancellationToken: Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable("REACAO_TCL_SEM_RET", null);
        }

        Assert.Contains(byTcl.Results.Diagnostics, d => d.Code == BridgeDiagnostics.ReducedPrecision);
        var a = byPython.Results.Bucklings[0].Factors;
        var b = byTcl.Results.Bucklings[0].Factors;
        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            // Sem -ret a Kg é só a da corda: a carga crítica sai um pouco acima da consistente (pilar de 4 barras).
            Output.WriteLine($"modo {i + 1}: consistente {a[i]:G8}, só da corda {b[i]:G8}");
            Assert.InRange(b[i] / a[i], 1.0, 1.2);
        }
    }
}
