using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Prédio de concreto de um pavimento lançado à mão pela tela (percurso de 25/12): pilares e vigas de concreto pela
/// ferramenta Barra, laje, apoios, carga na laje, vento e cálculo, sem gerador. Cada passo em que o usuário travava ou
/// precisava adivinhar virou uma conferência. Sem conta de engenharia: só o que a tela faz.
/// </summary>
public sealed class ModelFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private void Frame()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.member");
        var o = vm.Tools.Options;
        o.Chain = false;
        // A barra oferecia só perfis de aço; escolher o concreto leva ao primeiro retângulo de concreto.
        Assert.Contains(o.Sections, s => s.Name.StartsWith("Ret ", StringComparison.Ordinal));
        o.Material = o.Materials.First(m => m.Name == "C25");
        Assert.StartsWith("Ret ", o.Section!.Name, StringComparison.Ordinal);
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Column));
        var plane = WorkPlane.Horizontal(0);
        double[] xs = [0, 5, 10], ys = [0, 4];
        foreach (var x in xs)
            foreach (var y in ys)
            {
                vm.Tools.Point(new Vec3(x, y, 0), plane);
                vm.Tools.Point(new Vec3(x, y, 3), plane);
            }

        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Beam));
        foreach (var y in ys)
            for (var i = 0; i + 1 < xs.Length; i++)
            {
                vm.Tools.Point(new Vec3(xs[i], y, 3), plane);
                vm.Tools.Point(new Vec3(xs[i + 1], y, 3), plane);
            }

        foreach (var x in xs)
        {
            vm.Tools.Point(new Vec3(x, 0, 3), plane);
            vm.Tools.Point(new Vec3(x, 4, 3), plane);
        }

        vm.Interaction.Tool = ToolMode.Select;
        Assert.All(vm.Session.Document.Members.Values, m => Assert.Equal("C25", m.Material.Name));
        vm.Registry.Run("model.support");
        vm.Tools.Pick(SelectionSet.Of(nodes: [.. vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id)]));
        vm.Interaction.Tool = ToolMode.Select;
    }

    [Fact]
    public void Carga_diz_o_caso_e_o_vento_cria_os_panos_das_fachadas()
    {
        Frame();
        var vm = _s.Vm;
        vm.Registry.Run("model.slab");
        var top = WorkPlane.Horizontal(3);
        foreach (var p in new[] { new Vec3(0, 0, 3), new Vec3(10, 0, 3), new Vec3(10, 4, 3), new Vec3(0, 4, 3) })
            vm.Tools.Point(p, top);
        Assert.True(vm.Tools.FinishPlate());
        vm.Interaction.Tool = ToolMode.Select;

        // No arquivo novo o caso ativo é o peso próprio: a tela diz isso antes e depois do clique.
        var active = vm.Session.Document.LoadCases.First().Name;
        vm.Registry.Run("loads.surface");
        Assert.Equal(_s.L.Format("tool.load.case", active), vm.Tools.Message);
        vm.Tools.Pick(SelectionSet.Of(plates: [.. vm.Session.Document.Plates.Keys]));
        Assert.EndsWith(_s.L.Format("tool.load.inCase", active), vm.Tools.Message, StringComparison.Ordinal);
        vm.Interaction.Tool = ToolMode.Select;

        // Sem panos o vento travava ("o modelo não tem panos"): agora cria um por vão nas quatro fachadas, no mesmo passo.
        Assert.Empty(vm.Session.Document.LoadPanels);
        var before = vm.Session.Document;
        Assert.True(vm.Registry.Run("loads.wind"));
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Assert.Equal("", vm.Wind.Error);
        var d = vm.Session.Document;
        Assert.Equal(6, d.LoadPanels.Count); // 2 vãos em cada fachada longa e 1 em cada curta
        Assert.All(d.LoadPanels.Values, p => Assert.True(Plate.IsVertical(p.Outline)));
        Assert.Contains(_s.L.Format("wind.facadePanels", 6), vm.Wind.Summary);
        Assert.Contains(d.LoadCases, c => c.WindOrigin is not null);
        vm.Registry.Run("edit.undo");
        Assert.Empty(vm.Session.Document.LoadPanels);
        Assert.Equal(before.LoadCases.Count, vm.Session.Document.LoadCases.Count);
    }

    [Fact]
    public async Task Troca_de_perfil_em_lote_depois_do_calculo_avisa_que_os_resultados_ficaram_velhos()
    {
        Frame();
        var vm = _s.Vm;
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        var beam = vm.Session.Document.Members.Values.First(m => m.Design?.Role == MemberRole.Beam);
        vm.Interaction.Selection = SelectionSet.Of(members: [beam.Id]);
        vm.Registry.Run("select.similar");
        var count = vm.Interaction.Selection.Members.Count;
        Assert.Equal(13, count); // pilares e vigas com a mesma seção vêm juntos, e a mensagem diz quantos
        Assert.Equal(_s.L.Format("select.similar.done", count, beam.Section.Name), vm.Message);

        vm.Interaction.Selection = SelectionSet.Of(members: [.. vm.Session.Document.Members.Values.Where(m => m.Design?.Role == MemberRole.Beam).Select(m => m.Id)]);
        var wider = ConcreteSections.TryParse("Ret 20×50", out var p) ? p!.ToCoreSection() : null;
        vm.Dock.Properties.PickSection = _ => Task.FromResult(wider);
        await vm.Dock.Properties.Fields.OfType<PickerField>().First(f => f.Label == _s.L["properties.section"]).PickCommand.ExecuteAsync(null);
        Assert.Equal(7, vm.Session.Document.Members.Values.Count(m => m.Section.Name == wider!.Name));
        Assert.Equal(_s.L["results.changed"], vm.Message);
    }
}
