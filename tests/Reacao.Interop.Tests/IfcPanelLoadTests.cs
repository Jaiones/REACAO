using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Interop.Ifc;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>Carga de pano no IFC: vai repartida nas barras, em poucos trechos com a mesma força e o mesmo momento.</summary>
public sealed class IfcPanelLoadTests
{
    [Theory]
    [InlineData(PanelDistribution.TwoWay)]
    [InlineData(PanelDistribution.OneWay)]
    public void Panel_wind_survives_the_round_trip(PanelDistribution distribution)
    {
        // Quadro de 6 × 4 m engastado nos quatro cantos, com 0,8 kN/m² de sucção.
        var steel = new Material("Aço", 2e8, 77, 7.7e7);
        var section = new Section("Barra", 1e-2, 1e-4, 1e-4, 1e-5);
        var model = new StructuralModel();
        Node[] n = [model.AddNode(1, 0, 0, 3), model.AddNode(2, 6, 0, 3), model.AddNode(3, 6, 4, 3), model.AddNode(4, 0, 4, 3)];
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, steel));
            model.AddSupport(new Support(n[i], [true, true, true, true, true, true]));
        }

        model.SetLoadPanel(new LoadPanel(1, [new(0, 0, 3), new(6, 0, 3), new(6, 4, 3), new(0, 4, 3)], distribution) { SpanDirection = distribution == PanelDistribution.OneWay ? new Vector3(0, 1, 0) : null });
        var wind = new LoadCase("Vento") { Nature = LoadNature.Wind };
        wind.Add(new PanelLoad(1, 0.8, LoadDirection.GlobalZ));
        model.AddLoadCase(wind);

        var export = IfcExporter.Export(model);
        Assert.Contains(export.Warnings, w => w.Contains("repartida nas barras"));
        Assert.DoesNotContain(export.Warnings, w => w.Contains("sem equivalente"));
        // O Reação lê o pano de volta do conjunto Reacao_Model; outro programa (aqui, o arquivo sem esse conjunto) fica com a carga nas barras.
        var own = IfcImporter.Import(export.Text).Model.LoadCases[0];
        Assert.Equal((1, 0, 0), (own.PanelLoads.Count, own.DistributedLoads.Count, own.UniformLoads.Count));
        var back = IfcImporter.Import(IfcReacaoSetsTests.WithoutReacaoElements(export.Text)).Model;
        Assert.InRange(back.LoadCases[0].DistributedLoads.Count + back.LoadCases[0].UniformLoads.Count, 2, 16);

        var a = AnalysisModel.Build(model).Model;
        var (before, after) = (LinearStaticAnalysis.Run(a, a.LoadCases[0]), LinearStaticAnalysis.Run(back, back.LoadCases[0]));
        Assert.Equal(-0.8 * 24, back.Nodes.Sum(x => after.Reaction(x.Id).Fz), 6);
        foreach (var node in model.Nodes)
        {
            Assert.Equal(before.Reaction(node.Id).Fz, after.Reaction(node.Id).Fz, 2);
            Assert.InRange(after.Reaction(node.Id).My - before.Reaction(node.Id).My, -0.05, 0.05); // trapézio trocado por trechos
        }
    }

    /// <summary>Mesma carga com 30 lajes de steel deck: um aviso só, para os outros aparecerem na barra de mensagens.</summary>
    [Fact]
    public void Slabs_with_the_same_loss_share_one_warning()
    {
        var concrete = new Material("C25", 2.4e7, 25);
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        for (var i = 0; i < 30; i++)
            model.SetPlate(new Plate(i + 1, [new(4 * i, 0, 3), new(4 * i + 4, 0, 3), new(4 * i + 4, 4, 3), new(4 * i, 4, 3)], 0.15, concrete, 1)
            {
                System = new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Product = "MF-75", Topping = 0.075 },
            });
        Assert.Contains("e mais 20", Assert.Single(IfcExporter.Export(model).Warnings));
    }
}
