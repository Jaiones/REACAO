using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Itens 7, 8, 9 e 13 da avaliação: aba Configuração com unidades, análise, aço, concreto, materiais, perfis do
// usuário e biblioteca, e o balão "?" das opções da norma.
public sealed class ConfigurationTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private CriteriaViewModel C => _s.Vm.Criteria!;

    [Fact]
    public async Task Units_change_what_the_screen_shows_and_are_kept_in_the_preferences()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.units");
        Assert.Equal((int)CriteriaSection.Units, C.SelectedSection);
        var force = (ChoiceField)C.UnitFields[0];
        force.Selected = force.Items.Single(i => i.Label == "tf");
        var length = (ChoiceField)C.UnitFields[1];
        length.Selected = length.Items.Single(i => i.Label == "cm");

        Assert.Equal(new DisplayUnits(ForceUnit.TonneForce, LengthUnit.Centimeter), _s.Vm.Units);
        Assert.Equal("tf · cm · °C", _s.Vm.StatusBar.Units);
        Assert.Equal(_s.Vm.Units, _s.Vm.Display.Units);
        Assert.Equal(_s.Vm.Units, new Reacao.App.Settings.UserSettingsStore(_s.Store.Path).Load().Units);
        // 9,80665 kN = 1 tf; 1 kN·m = 100 kN·cm.
        Assert.Equal("1 tf", _s.Vm.Units.Format(9.80665, Quantity.Force, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("100 tf·cm", _s.Vm.Units.Format(9.80665, Quantity.Moment, System.Globalization.CultureInfo.InvariantCulture));

        // Extremos dos resultados na unidade escolhida.
        _s.Vm.RunAnalysisNow();
        Assert.Contains("tf·cm", _s.Vm.ResultsView.Extremes()!.Value.Text);
    }

    [Fact]
    public async Task Pages_for_analysis_materials_user_profiles_and_library()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.analysis");
        var engine = (ChoiceField)C.AnalysisFields[0];
        engine.Selected = engine.Items.Single(i => Equals(i.Value, AnalysisEngine.OpenSees));
        Assert.Equal(AnalysisEngine.OpenSees, _s.Vm.Session.Document.Analysis.Engine);

        _s.Vm.Registry.Run("model.material");
        Assert.Contains(C.SteelMaterials, m => m.Name == "ASTM A572 Grau 50" && m.InUse);
        Assert.Contains(C.ConcreteMaterials, m => m.Name == "C30");

        _s.Vm.OpenCriteria(CriteriaSection.UserProfiles);
        Assert.NotNull(C.UserProfiles);
        _s.Vm.Registry.Run("criteria.library");
        Assert.True(C.Library!.IsBrowser);
        Assert.NotEmpty(C.Library.Shapes);
        Assert.Equal("Configuração do projeto", C.Title);
    }

    [Fact]
    public async Task Norm_options_have_help_balloons()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.actions");
        C.SelectedLevel = C.Levels.Single(l => l.Value == CriteriaLevel.Advanced);
        Assert.All(C.Options, o => Assert.True(o.HasHelp));
        Assert.Contains("γ", C.Options.Single(o => o.Key == "estrutura").Help);
        Assert.Contains("Padrão da norma", C.Options.Single(o => o.Key == "subconjuntos").Help);
    }
}
