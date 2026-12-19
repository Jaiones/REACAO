using Reacao.App.ViewModels;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Resultados do caso sísmico na tela (grupo próprio, rótulo com Cd/I) e animação dos modos.</summary>
public sealed class SeismicResultsScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ResultsDisplay R => _s.Vm.ResultsView;

    private async Task RunExampleWithSeismicAsync()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.True(_s.Vm.Registry.Run("loads.seismic"));
        var v = _s.Vm.Seismic!;
        v.GroundAcceleration = "0,10";
        v.Site = v.Sites.Single(x => x.Value == Codes.Seismic.SiteClass.D);
        v.Category = v.Categories.Single(x => x.Value == 2);
        v.System = v.Systems.Single(x => x.Value.Id == "portico-concreto-intermediario");
        v.SaveCommand.Execute(null);
        Assert.Equal("", v.Error);
        await _s.Vm.RunAnalysisAsync();
        await _s.Vm.RunModeAnalysisAsync(ResultKind.Mode);
    }

    [Fact]
    public async Task Seismic_case_has_its_own_group_with_the_cd_over_i_factor_and_draws_forces_and_reactions()
    {
        await RunExampleWithSeismicAsync();

        var seismic = R.Groups.Single(g => g.Value == ResultGroup.Seismic);
        Assert.Equal("Casos sísmicos", seismic.Label);
        R.SelectedGroup = seismic;
        // Pórtico intermediário de concreto: Cd = 4,5; categoria 2: I = 1,25 (NBR 15421:2006, tabelas 6 e 3).
        Assert.Equal("Sismo — máximos da combinação modal, u × Cd/I = 3,6", Assert.Single(R.States).Label);
        Assert.Equal(ResultKind.Seismic, R.Current!.Kind);
        Assert.False(R.IsMode);

        R.SetQuantity(DiagramQuantity.My);
        R.ShowReactions = true;
        Assert.NotEmpty(R.Overlay!.Deformed);
        Assert.NotEmpty(R.Overlay.Diagrams);
        Assert.NotEmpty(R.Overlay.Reactions);
    }

    [Fact]
    public async Task Mode_animation_swings_the_mode_shape_between_plus_and_minus()
    {
        await RunExampleWithSeismicAsync();
        R.SelectedGroup = R.Groups.Single(g => g.Value == ResultGroup.Modes);
        Assert.True(R.IsMode);
        var still = R.Overlay!.Deformed;

        R.Animate = true;
        R.Step(ResultsDisplay.AnimationPeriod / 4); // sen = 1: a deformada parada
        var plus = R.Overlay!.Deformed;
        R.Step(ResultsDisplay.AnimationPeriod / 4); // sen = 0: a posição original
        var zero = R.Overlay!.Deformed;
        R.Step(ResultsDisplay.AnimationPeriod / 4); // sen = −1: o espelho
        var minus = R.Overlay!.Deformed;

        for (var i = 0; i < still.Count; i++)
        {
            for (var k = 0; k < still[i].Points.Count; k++)
            {
                Assert.Equal(still[i].Points[k].X, plus[i].Points[k].X, 9);
                Assert.Equal(still[i].Points[k].Z, plus[i].Points[k].Z, 9);
                Assert.Equal(2 * zero[i].Points[k].X - plus[i].Points[k].X, minus[i].Points[k].X, 9);
                Assert.Equal(2 * zero[i].Points[k].Z - plus[i].Points[k].Z, minus[i].Points[k].Z, 9);
            }
        }

        // Fora dos modos a animação não mexe no desenho.
        R.SelectedGroup = R.Groups.Single(g => g.Value == ResultGroup.Cases);
        var caseOverlay = R.Overlay;
        R.Step(0.3);
        Assert.Same(caseOverlay, R.Overlay);
    }
}
