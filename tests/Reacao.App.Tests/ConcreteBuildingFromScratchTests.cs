using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Prédio de concreto pequeno feito do zero só pela tela (25/12): 2 × 5 m por 2 × 4 m, 3 pavimentos de 3 m, C30. O gerador já
// põe a laje maciça de cada piso (antes eram 5 cliques por pavimento na ferramenta Laje), a carga vai nas três lajes de uma
// vez pelo inspetor (antes, laje por laje), vento, cálculo, verificação de vigas, pilares e lajes e sapatas em todos os apoios.
public sealed class ConcreteBuildingFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Small_concrete_building_goes_from_generator_to_footings_without_extra_steps()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Assert.False(g.HasSpaceSlabs); // aço: sem laje maciça
        g.Material = g.Materials.Single(m => m.Name == "C30");
        Assert.True(g.HasSpaceSlabs);
        Assert.Equal("Ret 20x40", g.ColumnSection!.Name);
        g.SpansText = "2x5";
        g.SpansYText = "2x4";
        g.HeightsText = "3x3";
        g.SpaceSlabText = "abc";
        Assert.False(g.Generate());
        Assert.Equal(_s.L["gen.space.slabInvalid"], g.Message);
        g.SpaceSlabText = "0,12";
        Assert.True(g.Generate(), g.Message);
        Assert.EndsWith(_s.L.Format("gen.space.slabs", 3), g.Message, StringComparison.Ordinal);

        var d = vm.Session.Document;
        Assert.Equal(63, d.Members.Count);
        Assert.Equal(3, d.Plates.Count);
        Assert.All(d.Plates.Values, p => Assert.Equal((0.12, "C30"), (p.Thickness, p.Material.Name)));
        Assert.Equal([3.0, 6.0, 9.0], d.Plates.Values.Select(p => p.Outline[0].Z).Order());
        // Os panos de piso saem (a carga vai na laje); os de fachada ficam para o vento.
        Assert.Equal(24, d.LoadPanels.Count);
        Assert.All(d.LoadPanels.Values, p => Assert.NotEqual(p.Outline.Min(v => v.Z), p.Outline.Max(v => v.Z)));

        // Revestimento e uso nas três lajes de uma vez.
        var perm = d.LoadCases.First(c => c.Nature == LoadNature.Permanent);
        var live = d.LoadCases.First(c => c.Nature == LoadNature.Variable);
        vm.Interaction.Selection = vm.Interaction.Selection with { Plates = [.. d.Plates.Keys] };
        PanelLoadsField Loads() => vm.Dock.Properties.Fields.OfType<PanelLoadsField>().Single();
        Assert.Empty(Loads().Rows);
        foreach (var (key, q) in new[] { (perm.Key, "1"), (live.Key, "2") })
        {
            var f = Loads();
            f.Case = f.Cases.Single(c => c.Value == key);
            f.Magnitude = q;
            f.AddCommand.Execute(null);
            Assert.Equal("", f.Error);
        }

        d = vm.Session.Document;
        Assert.Equal([-1.0, -1.0, -1.0], d.LoadCases.Single(c => c.Key == perm.Key).Loads.OfType<PlatePressure>().Select(p => p.Value));
        Assert.Equal(3, d.LoadCases.Single(c => c.Key == live.Key).Loads.OfType<PlatePressure>().Select(p => p.Plate).Distinct().Count());
        vm.Registry.Run("edit.undo");
        Assert.Empty(vm.Session.Document.LoadCases.Single(c => c.Key == live.Key).Loads.OfType<PlatePressure>());
        vm.Registry.Run("edit.redo");

        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        Assert.True(vm.Registry.Run("design.concrete"));
        await vm.LastOperation;
        var cc = vm.ConcreteChecks!;
        Assert.Equal(63, cc.Rows.Count);
        Assert.All(cc.Rows, r => Assert.Equal(CheckStatus.Ok, r.Result.Status));
        Assert.Equal(3, cc.SlabRows.Count);

        Assert.True(vm.Registry.Run("model.foundations"));
        vm.Foundations!.Soil = "250";
        vm.Foundations.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", vm.Foundations.Error);
        d = vm.Session.Document;
        Assert.Equal(9, d.Foundations.Count);
        Assert.All(FoundationChecks.Run(ModelBridge.ToModel(d), vm.ResultsView.Set), c => Assert.Equal(CheckStatus.Ok, c.Result.Status));
    }
}
