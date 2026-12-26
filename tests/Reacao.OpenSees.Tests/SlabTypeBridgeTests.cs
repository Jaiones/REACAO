using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Lajes por tipo levadas ao OpenSees com o modelo equivalente que o Reação monta (<see cref="AnalysisModel.Build"/>): os
/// casos dos testes do Solver em <c>SlabTypeAnalysisTests</c>.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class SlabTypeBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private static readonly Material Concrete = new("concreto", 30e6, 0, 30e6 / 2.4);

    /// <summary>Alveolar de 6 × 2,4 m que sobe 1,5 m: a pressão normal nas faixas inclinadas vira componentes globais nas barras.</summary>
    [Fact]
    public async Task Pressao_normal_em_faixas_inclinadas()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, new Vector3[] { new(0, 0, 0), new(6, 0, 1.5), new(6, 2.4, 1.5), new(0, 2.4, 0) }, 0.2, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.HollowCore) { Direction = new Vector3(6, 0, 1.5), Product = "LP 20", InertiaPerMeter = 8e-4, SelfWeight = 2.8 },
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -5, ShellLoadDirection.LocalZ));
        var a = AnalysisModel.Build(model).Model;
        foreach (var n in a.Nodes.Where(n => n.X is < 1e-9 or > 6 - 1e-9).ToList())
        {
            a.AddSupport(new Support(n, [true, true, true, true, false, true]));
        }

        // Faixas biapoiadas: o momento nas pontas é zero, e o arredondamento do OpenSees (10⁻¹⁵) não tem escala para comparar.
        var (report, _, opensees) = await CompareAsync(a, [new StaticAnalysis(a.LoadCases[0])]);
        Assert.True(opensees.Export.Supported);
        var values = report.Items.Where(i => Math.Max(Math.Abs(i.Reference), Math.Abs(i.Other)) > 1e-9).ToList();
        Assert.Contains(values, i => i.Quantity == ComparedQuantity.DiagramMoment);
        Assert.Contains(values, i => i.Quantity == ComparedQuantity.ReactionForce);
        Assert.All(values, i => Assert.True(i.WithinTolerance, $"{i.Location}: {i.Reference:G9} × {i.Other:G9}"));
    }

    /// <summary>Nervurada de 4 × 6 m com 30% da rigidez à flexão na capa e nas nervuras (<see cref="Plate.StiffnessFactor"/>).</summary>
    [Fact]
    public async Task Fator_de_rigidez_nas_nervuras()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, new Vector3[] { new(0, 0, 0), new(4, 0, 0), new(4, 6, 0), new(0, 6, 0) }, 0.30, Concrete, 0.25)
        {
            System = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.6, RibWidth = 0.1, TotalHeight = 0.30, Topping = 0.05 },
            StiffnessFactor = 0.3,
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -5, ShellLoadDirection.GlobalZ));
        var a = AnalysisModel.Build(model).Model;
        foreach (var n in a.Nodes.Where(n => n.X is < 1e-9 or > 4 - 1e-9).ToList())
        {
            var corner = n.X < 1e-9 && n.Y < 1e-9;
            a.AddSupport(new Support(n, [n.X < 1e-9, corner, true, false, false, corner]));
        }

        await AssertAgreesAsync(a, [new StaticAnalysis(a.LoadCases[0])]);
    }
}
