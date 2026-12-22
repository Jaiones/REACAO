using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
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

    /// <summary>
    /// O galpão com o ELU 02 inteiro (peso próprio e cargas de barra): as cargas de barra vão aos nós pelas forças de
    /// engastamento na geometria inicial nos dois motores.
    /// </summary>
    [Fact]
    public async Task Galpao_com_cargas_de_barra()
    {
        var shed = TensionBracingBridgeTests.Shed();
        var load = TensionBracingBridgeTests.Elu02(shed, true).LoadCase;
        var (report, _, opensees) = await CompareAsync(shed, new EngineAnalysis[] { new LargeDisplacementRequest(load) }, tolerance: 1e-4);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// Pórtico plano com viga inclinada rotulada numa ponta e carga uniforme, pilar com carga linear em trecho e
    /// concentrada, treliça carregada e peso próprio: todas as cargas de barra aos nós na geometria inicial.
    /// </summary>
    [Fact]
    public async Task Portico_com_cargas_de_barra()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 4);
        var c = model.AddPlaneNode(3, 6, 5);
        var d = model.AddPlaneNode(4, 6, 0);
        var column = Section.Plane("pilar", 0.006, 8e-5);
        var left = model.AddMember(new Member(1, a, b, column, steel));
        var rafter = model.AddMember(new Member(2, b, c, Section.Plane("viga", 0.005, 6e-5), steel) { ConnectionAtEnd = EndConnection.Pinned });
        model.AddMember(new Member(3, d, c, column, steel));
        var tie = model.AddMember(new Member(4, a, c, Section.Plane("barra", 0.001, 1e-8), steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Pinned(d));
        var load = model.AddLoadCase(new LoadCase("cargas", includeSelfWeight: true)
            .Add(new NodalLoad(b, Fx: 15))
            .Add(new MemberDistributedLoad(rafter, LoadDirection.GlobalZ, -12, -12))
            .Add(new MemberDistributedLoad(left, LoadDirection.GlobalX, 3, 9, 1.0, 3.5))
            .Add(new MemberPointLoad(left, LoadDirection.GlobalX, 20, 2.2))
            .Add(new MemberDistributedLoad(tie, LoadDirection.GlobalZ, -0.5, -0.5)));
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new LargeDisplacementRequest(load) }, tolerance: 1e-6);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(x => x.Message)));
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }
}

/// <summary>Cabos com catenária (Irvine) em grandes deslocamentos contra o CatenaryCable do OpenSees.</summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class CableBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private static readonly Section Rope = new("cabo", 5e-4, 1e-9, 1e-9, 1e-9);

    /// <summary>
    /// Mastro de 12 m engastado na base, com quatro estais frouxos (comprimento 0,5% maior que a corda) e vento na ponta.
    /// O estai de barlavento estica e o de sotavento fica quase só com o peso próprio.
    /// </summary>
    internal static (StructuralModel Model, LargeDisplacementRequest Request) GuyedMast()
    {
        var model = new StructuralModel();
        var steel = PendingFeaturesBridgeTests.Steel;
        var mast = new Section("mastro", 0.006, 3e-5, 3e-5, 6e-5);
        var previous = model.AddNode(1, 0, 0, 0);
        model.AddSupport(Support.Fixed(previous));
        for (var i = 1; i <= 4; i++)
        {
            var next = model.AddNode(i + 1, 0, 0, 3 * i);
            model.AddMember(new Member(i, previous, next, mast, steel));
            previous = next;
        }

        var cables = new[] { (9.0, 0.0), (0.0, 9.0), (-9.0, 0.0), (0.0, -9.0) }.Select((p, i) =>
        {
            var anchor = model.AddNode(10 + i, p.Item1, p.Item2, 0);
            model.AddSupport(Support.Pinned(anchor));
            return new CableElement(model.AddMember(new Member(10 + i, anchor, previous, Rope, steel, MemberBehavior.Truss)), 15 * 1.005, 0.04);
        }).ToArray();
        var load = model.AddLoadCase(new LoadCase("vento").Add(new NodalLoad(previous, Fx: 25, Fy: 8, Fz: -20)));
        return (model, new LargeDisplacementRequest(load, 5, cables));
    }

    /// <summary>Teleférico de 60 m em seis cabos com cargas nos nós, apoios desnivelados e um tirante comum na mesma análise.</summary>
    internal static (StructuralModel Model, LargeDisplacementRequest Request) Ropeway()
    {
        var model = new StructuralModel();
        var steel = PendingFeaturesBridgeTests.Steel;
        var nodes = Enumerable.Range(0, 7).Select(i => model.AddNode(i + 1, 10 * i, 0, i - 0.8 * i * (6 - i))).ToArray();
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.Pinned(nodes[6]));
        var cables = Enumerable.Range(0, 6).Select(i =>
        {
            var m = model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Rope, steel, MemberBehavior.Truss));
            return new CableElement(m, 1.002 * m.Length, 0.05);
        }).ToArray();
        var anchor = model.AddNode(20, 30, 8, -15);
        model.AddSupport(Support.Pinned(anchor));
        model.AddMember(new Member(20, anchor, nodes[3], new Section("tirante", 3e-4, 1e-9, 1e-9, 1e-9), steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        var load = new LoadCase("cargas");
        foreach (var n in nodes.Skip(1).Take(5))
        {
            load.Add(new NodalLoad(n, Fy: n.Id == 3 ? -4 : -1, Fz: -6 * n.Id));
        }

        return (model, new LargeDisplacementRequest(model.AddLoadCase(load), 5, cables));
    }

    [Theory]
    [InlineData("mastro estaiado")]
    [InlineData("teleférico")]
    public async Task Cabos(string name)
    {
        var (model, request) = name == "teleférico" ? Ropeway() : GuyedMast();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { request }, tolerance: 1e-8);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.True(reacao.Statics[0].Displacements.Values.Max(d => Math.Abs(d.Ux)) > 0.1, "o deslocamento precisa ser grande para o teste ter sentido");
        // Rotação finita no espaço: o OpenSees soma os incrementos e o Reação dá o vetor de rotação; diferem em 2ª ordem no giro (θx·θy/2).
        Assert.All(report.Summaries, s => Assert.True(s.MaxRelativeDifference < (s.Quantity == ComparedQuantity.Rotation ? 1e-2 : 1e-8), $"{s.Quantity} {s.MaxRelativeDifference:E2}"));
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
        var q = OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(load) });
        Assert.True(q.Supported, string.Join(" | ", q.Blocking.Select(d => d.Message)));
        Assert.DoesNotContain("eleLoad", q.Script);

        var nodal = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -1)));
        var analyses = new EngineAnalysis[] { new LargeDisplacementRequest(nodal) };
        var python = OpenSeesExporter.Export(model, analyses);
        Assert.True(python.Supported, string.Join(" | ", python.Blocking.Select(d => d.Message)));
        Assert.Contains("lambda: _grandes(0, \"P (grandes deslocamentos)\", 10, carga_0,", python.Script);
        Assert.Contains("lappend ANALISES [list grandes 0 \"P (grandes deslocamentos)\" 10 carga_0 $RECALQUES_0]", OpenSeesExporter.Export(model, analyses, ScriptLanguage.Tcl).Script);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(nodal, 0) }).Supported);
    }

    /// <summary>O cabo troca o elemento no modelo inteiro: outra análise no mesmo pedido bloqueia.</summary>
    [Fact]
    public void Cabo_nao_mistura_com_outra_analise()
    {
        var (model, request) = CableBridgeTests.GuyedMast();
        Assert.True(OpenSeesExporter.Export(model, new EngineAnalysis[] { request }).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { request, new StaticAnalysis(request.LoadCase) }).Supported);
    }
}
