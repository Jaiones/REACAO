using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Espectro de resposta pela ponte (roteiro 7.3a): a resposta máxima de cada modo (φ·Γ·Sa/ω², Chopra, Dynamics of
/// Structures, cap. 13) sai do <c>responseSpectrumAnalysis</c> do OpenSees e do <see cref="ResponseSpectrumAnalysis"/>
/// do Reação; a combinação modal é a mesma regra para os dois (<see cref="SpectrumCombination"/>).
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class SpectrumBridgeTests : BridgeTestBase
{
    // Espectro em patamar e ramo descendente, com pontos que não começam em T = 0 (o primeiro valor vale antes dele).
    internal static readonly ResponseSpectrum Spectrum = new(new[] { 0.1, 0.5, 2.0, 4.0 }, new[] { 2.5, 2.5, 0.625, 0.3 }, 9.81);

    public SpectrumBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    internal static StructuralModel PlaneFrame()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var previous = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 6, 0) };
        foreach (var n in previous)
        {
            model.AddSupport(Support.Fixed(n));
        }

        var (id, member) = (2, 0);
        for (var level = 1; level <= 3; level++)
        {
            var current = new[] { model.AddPlaneNode(++id, 0, 3.2 * level), model.AddPlaneNode(++id, 6, 3.2 * level) };
            model.AddMember(new Member(++member, previous[0], current[0], section, PendingFeaturesBridgeTests.Steel));
            model.AddMember(new Member(++member, previous[1], current[1], section, PendingFeaturesBridgeTests.Steel));
            model.AddMember(new Member(++member, current[0], current[1], section, PendingFeaturesBridgeTests.Steel));
            previous = current;
        }

        return model;
    }

    [Theory]
    [InlineData(ModalCombination.Srss)]
    [InlineData(ModalCombination.Cqc)]
    [InlineData(ModalCombination.Absolute)]
    [InlineData(ModalCombination.TenPercent)]
    public async Task Portico_plano_combinacoes(ModalCombination combination)
    {
        var options = new ModalOptions { Mass = MassFormulation.Lumped };
        var report = await AssertAgreesAsync(PlaneFrame(), new EngineAnalysis[] { new SpectrumRequest(4, Spectrum, GroundDirection.X, combination, 0.05, options) }, tolerance: 1e-9);
        Assert.Contains(report.Summaries, s => s.Analysis == "Espectro X" && s.Quantity == ComparedQuantity.ReactionForce);
        Assert.Contains(report.Summaries, s => s.Analysis == "Espectro X" && s.Quantity == ComparedQuantity.EndMoment);
    }

    /// <summary>Modos com período além do último ponto do espectro: vale o último valor, como no Reação.</summary>
    [Fact]
    public async Task Periodo_alem_do_ultimo_ponto()
    {
        var spectrum = new ResponseSpectrum(new[] { 0.001, 0.002 }, new[] { 2.5, 1.5 }, 9.81);
        await AssertAgreesAsync(PlaneFrame(), new EngineAnalysis[] { new SpectrumRequest(3, spectrum, GroundDirection.X, Options: new ModalOptions { Mass = MassFormulation.Lumped }) }, tolerance: 1e-9);
    }

    /// <summary>
    /// Pórtico espacial com barras inclinadas, giro de seção e balanço, massa consistente (tubo, em que J é o momento
    /// polar), movimento da base em Y e seis modos.
    /// </summary>
    [Fact]
    public async Task Portico_espacial_massa_consistente_em_Y()
    {
        var section = new Section("tubo", 0.008, 1.0e-4, 1.0e-4, 2.0e-4);
        var steel = PendingFeaturesBridgeTests.Steel;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.4, 0.2, 3.4);
        var n3 = model.AddNode(3, 5, 1, 4.0);
        var n4 = model.AddNode(4, 5, 1, 0);
        var n5 = model.AddNode(5, 5, 4.5, 4.0);
        model.AddMember(new Member(1, n1, n2, section, steel) { RollAngle = 0.5 });
        model.AddMember(new Member(2, n2, n3, section, steel) { RollAngle = -0.2 });
        model.AddMember(new Member(3, n4, n3, section, steel));
        model.AddMember(new Member(4, n3, n5, section, steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new SpectrumRequest(6, Spectrum, GroundDirection.Y, Options: new ModalOptions { Mass = MassFormulation.Consistent }) }, tolerance: 1e-9);
    }
}

/// <summary>Espectro: combinação e exportação, sem o OpenSees.</summary>
public class SpectrumExportTests
{
    /// <summary>A combinação da ponte, aplicada às respostas modais do Reação, dá o mesmo que o próprio motor.</summary>
    [Theory]
    [InlineData(ModalCombination.Srss)]
    [InlineData(ModalCombination.Cqc)]
    [InlineData(ModalCombination.Absolute)]
    [InlineData(ModalCombination.TenPercent)]
    public void Combinacao_igual_a_do_motor(ModalCombination combination)
    {
        var model = SpectrumBridgeTests.PlaneFrame();
        var request = new SpectrumRequest(4, SpectrumBridgeTests.Spectrum, GroundDirection.X, combination, 0.05, new ModalOptions { Mass = MassFormulation.Lumped });
        var result = ReacaoEngine.Run(model, new EngineAnalysis[] { request });
        var combined = Assert.Single(result.Statics);
        var own = ResponseSpectrumAnalysis.Run(ModalAnalysis.Run(model, 4, request.Options), request.Spectrum, request.Direction, combination, 0.05);
        foreach (var node in model.Nodes)
        {
            Assert.Equal(own.Displacement(node.Id).Ux, combined.Displacements[node.Id].Ux, 12);
        }

        Assert.Equal(own.Reaction(1).Fx, combined.Reactions[1].Fx, 9);
        Assert.Equal(own.Reaction(1).My, combined.Reactions[1].My, 9);
    }

    [Fact]
    public void Script_tem_o_espectro_em_Python_e_em_Tcl()
    {
        var model = SpectrumBridgeTests.PlaneFrame();
        var analyses = new EngineAnalysis[] { new SpectrumRequest(3, SpectrumBridgeTests.Spectrum, GroundDirection.X) };
        var python = OpenSeesExporter.Export(model, analyses);
        Assert.True(python.Supported);
        Assert.Contains("lambda: _espectro(0, \"Espectro X\", 3, massas_0, [0.0, 0.1, 0.5, 2.0, 4.0, 1000004.0], [2.5, 2.5, 2.5, 0.625, 0.3, 0.3], 9.81, 1)", python.Script);
        Assert.Contains("def massas_0():", python.Script);

        var tcl = OpenSeesExporter.Export(model, analyses, ScriptLanguage.Tcl);
        Assert.True(tcl.Supported);
        Assert.Contains("lappend ANALISES [list espectro 0 \"Espectro X\" 3 massas_0 {0.0 0.1 0.5 2.0 4.0 1000004.0} {2.5 2.5 2.5 0.625 0.3 0.3} 9.81 1]", tcl.Script);
    }
}
