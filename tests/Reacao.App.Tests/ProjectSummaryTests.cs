using Reacao.Catalogs.Quantities;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Resumo do projeto: as duas vigas W 460 x 52,0 de 6 m de GroupOptimizeTests, com 200 kN/m a mais só na barra 1 (M = 900 kN·m,
// acima do M_Rd do perfil): o resumo conta uma que atende e uma que não, lista a que não atende e o clique leva à barra.
// A taxa de aço é a massa dos perfis sobre a área em planta (6 m × 3 m).
public sealed class ProjectSummaryTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Summary_counts_lists_and_selects_the_beams()
    {
        var model = ModelFile.FromJson(GroupOptimizeTests.Beams());
        var heavy = new LoadCase("Q2");
        heavy.Add(new MemberUniformLoad(model.GetMember(1), LoadDirection.GlobalZ, -200));
        model.AddLoadCase(heavy);
        model.AddCombination("ELU2", (heavy, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.RunAnalysisNow();

        Assert.True(_s.Vm.Registry.Run("results.summary"));
        var vm = _s.Vm.ProjectSummary!;
        await vm.RefreshAsync();

        var steel = Assert.Single(vm.Groups);
        Assert.Equal((1, 1), (steel.Ok + steel.Pending, steel.Fails));
        // A barra 2 atende, mas sai "com pendência": o modelo não tem combinação de serviço (flecha não verificada).
        Assert.Equal(["com pendência", "não atende"], vm.Items.Select(i => i.Status).Order());
        var item = Assert.Single(vm.Items, i => i.Status == "não atende");
        Assert.Equal(1, item.Member);
        Assert.Equal("não atende", item.Status);

        vm.Selected = item;
        Assert.Equal([1], _s.Vm.Interaction.Selection.Members);

        var rate = Quantities.SteelMass(model.Members) / Quantities.PlanArea(model.Members);
        Assert.Contains(vm.Rates, r => r.Contains(rate.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " kg/m²", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Summary_is_marked_outdated_after_an_edit_and_clears_on_refresh()
    {
        _s.Vm.Session.OpenJson(GroupOptimizeTests.Beams());
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenProjectSummaryAsync();
        var vm = _s.Vm.ProjectSummary!;
        var title = vm.Title;

        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.ModelEdits.MoveNodes([1], 0.5, 0, 0));
        Assert.NotEqual(title, vm.Title);

        _s.Vm.RunAnalysisNow();
        await vm.RefreshAsync();
        Assert.Equal(title, vm.Title);
        Assert.NotEmpty(vm.Groups);
    }
}
