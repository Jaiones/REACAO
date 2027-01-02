using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Galpão pré-moldado de 8 × 12 m do modelo vazio ao memorial, pelos comandos da tela: pilar, viga, consolo e cálice, com vento e P-Delta
/// (NBR 9062:2017, 7.3 e 7.7).
/// </summary>
public sealed class PrecastShedFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Small_precast_shed_with_corbels_and_sockets_reaches_the_memorial()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        g.Material = g.Materials.Single(m => m.Name == "C40 pré-moldado");
        Assert.Equal(MaterialKind.PrecastConcrete, g.Material.Kind);
        g.ColumnSection = Section("Ret 40x40");
        g.BeamSection = Section("Ret 30x60");
        (g.SpansText, g.SpansYText, g.HeightsText, g.SpaceSlabs) = ("8", "2x6", "5", false);
        Assert.True(g.Generate(), g.Message);

        // Consolo no critério das vigas e as pontas delas sobre ele.
        int[] beams = [.. vm.Session.Document.Members.Values.Where(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-6).Select(m => m.Id)];
        vm.Interaction.Selection = SelectionSet.Of(members: [.. beams]);
        vm.Registry.Run("model.releases");
        vm.OpenMemberDesign();
        vm.MemberDesign!.NormOptions.OfType<DesignText>().Single(t => t.Label.StartsWith("Consolo: altura", StringComparison.Ordinal)).Text = "0,40";
        vm.MemberDesign.ApplyOptionsCommand.Execute(null);
        vm.Releases!.SeatOnCorbelCommand.Execute(null);
        Assert.All(beams, id => Assert.Equal(0.30, vm.Session.Document.Members[id].OffsetAtStart.Length, 9)); // meio pilar mais 10 cm

        foreach (var nature in new[] { LoadNature.Permanent, LoadNature.Variable })
        {
            vm.Interaction.Selection = vm.Interaction.Selection with { Members = [], Panels = [.. vm.Session.Document.LoadPanels.Values.Where(p => p.Outline.All(v => v.Z > 4.9)).Select(p => p.Id)] };
            var field = vm.Dock.Properties.Fields.OfType<PanelLoadsField>().Single();
            field.Case = field.Cases.Single(c => c.Value == vm.Session.Document.LoadCases.First(x => x.Nature == nature).Key);
            field.Magnitude = "1";
            field.AddCommand.Execute(null);
        }

        vm.Registry.Run("loads.wind");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        await vm.RunAnalysisAsync(secondOrder: true);
        Assert.True(vm.HasResults);

        vm.Registry.Run("model.foundations");
        vm.Foundations!.Soil = "250";
        vm.Foundations.SocketEmbedment = "0,80";
        vm.Foundations.GenerateFootingsCommand.Execute(null);
        Assert.Equal("", vm.Foundations.Error);
        Assert.Equal(6, vm.Session.Document.Foundations.Count);
        Assert.All(vm.Session.Document.Foundations, f => Assert.Equal(new FoundationSocket(0.8, 0.2, 0.05, SocketInterface.Rough), f.Socket));
        // Reabrir a fundação traz o cálice de volta aos campos.
        vm.Foundations.SocketEmbedment = "";
        vm.Foundations.SelectedSaved = null;
        vm.Foundations.SelectedSaved = vm.Foundations.Saved[1];
        Assert.Equal("0,8", vm.Foundations.SocketEmbedment);

        await vm.RunAnalysisAsync(secondOrder: true);
        vm.OpenMemorial();
        var memorial = await vm.Memorial!.BuildAsync();
        Assert.Equal(6 + beams.Length + 6, memorial!.Elements.Count);
        Assert.All(memorial.Elements, e => Assert.Equal(CheckStatus.Ok, e.Status));
        Assert.Equal(beams.Length, memorial.Elements.Count(e => e.Checks.Any(c => c.Id == "CONSOLO")));
        foreach (var id in new[] { "CALICE_EMBUTIMENTO", "CALICE_PAREDE", "CALICE_BIELA", "CALICE_BARRAS", "CALICE_ANCORAGEM", "CALICE_PUNCAO" })
            Assert.Equal(6, memorial.Elements.Count(e => e.Checks.Any(c => c.Id == id)));
        Assert.Equal(6 + beams.Length, memorial.Elements.Count(e => e.Checks.Any(c => c.Id == "PECA_SOLTA")));
        Assert.DoesNotContain(memorial.Elements.SelectMany(e => e.Notes), n => n.Kind == CriteriaIssueKind.Error);

        static Section Section(string name) => ConcreteSections.TryParse(name, out var s) && s is not null ? CoreAdapters.ToCoreSection(s) : throw new ArgumentException(name);
    }
}
