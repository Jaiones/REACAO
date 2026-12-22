using System.Globalization;
using Reacao.App.ViewModels.Panes;
using Reacao.App.Views.Controls;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Verificação na faixa de baixo (pedido do João, 20/12, referência: CYPE 3D): abre embaixo na frente das mensagens, o 3D
// fica com as cores do aproveitamento em faixas de 20 % e, sobre a barra, o % e a verificação que governa. Mesma viga de
// MemberChecksTests (W 460 x 52,0, 6 m, 20 kN/m: M = qL²/8 = 90 kN·m; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class CheckBarTests : IDisposable
{
    private const double L = 6, Q = 20;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beam()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Checks_open_in_the_bottom_strip_with_hover_notes()
    {
        _s.Vm.Session.OpenJson(Beam());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.MemberChecks!;

        Assert.Same(_s.Vm.Dock.Bottom, vm.Owner);
        Assert.Same(vm, _s.Vm.Dock.Bottom!.ActiveDockable); // na frente das mensagens
        var row = Assert.Single(vm.Rows);
        var note = _s.Vm.Display.MemberHoverNotes![1];
        Assert.StartsWith("Barra 1 · W 460", note, StringComparison.Ordinal);
        Assert.Contains(row.Utilization!.Value.ToString("P0", CultureInfo.GetCultureInfo("pt-BR")), note, StringComparison.Ordinal);
        Assert.Contains(row.Governing, note, StringComparison.Ordinal);

        vm.ClearColorsCommand.Execute(null);
        Assert.Null(_s.Vm.Display.MemberHoverNotes);
    }

    [Fact]
    public async Task Design_view_hides_results_and_a_click_on_the_member_shows_its_check()
    {
        _s.Vm.Session.OpenJson(Beam());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.MemberChecks!;
        var view = _s.Vm.ActiveView!;

        // Só o dimensionamento no desenho: sem deformada, diagramas nem a barra de resultados.
        Assert.True(_s.Vm.ResultsView.DesignView);
        Assert.Null(_s.Vm.ResultsView.Overlay);
        Assert.False(view.ShowResultsBar);
        Assert.True(_s.Vm.HasResults);

        Assert.Null(vm.Selected);
        _s.Vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [1]);
        Assert.Equal(1, vm.Selected!.Member);
        Assert.NotEmpty(vm.CheckItems);

        vm.ClearColorsCommand.Execute(null);
        Assert.False(_s.Vm.ResultsView.DesignView);
        Assert.True(view.ShowResultsBar);
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.55, 0)]
    [InlineData(1.0, 0)]
    [InlineData(1.001, 1)]
    [InlineData(2.87, 1)]
    public void Two_colors_green_passes_red_fails(double utilization, int band) =>
        Assert.Equal(MemberChecksViewModel.Bands[band], MemberChecksViewModel.BandOf(utilization));

    [Fact]
    public void Criterion_gets_the_numbers_of_the_where_list_and_symbols_get_subscripts()
    {
        var c = CultureInfo.GetCultureInfo("pt-BR");
        var values = new Dictionary<string, double> { ["N_Sd"] = -40.207, ["N_Rd"] = 127.288, ["M_x,Sd"] = -112.826, ["M_x,Rd"] = 39.252 };
        Assert.Equal("40,207/127,288 + 8/9 · 112,826/39,252 ≤ 1,0",
            MemberChecksViewModel.Substitute("N_Sd/N_Rd + 8/9 · M_x,Sd/M_x,Rd ≤ 1,0", values, c));
        Assert.Null(MemberChecksViewModel.Substitute("N_Sd/N_Rd + M_y,Sd/M_y,Rd ≤ 1,0", values, c)); // falta M_y: não mostra meia conta
        var slenderness = new Dictionary<string, double> { ["L/r"] = 441.2, ["(L/r)_lim"] = 200 };
        Assert.Equal("441,2 ≤ 200", MemberChecksViewModel.Substitute("L/r ≤ (L/r)_lim", slenderness, c)); // símbolo composto
        slenderness.Remove("(L/r)_lim");
        Assert.Null(MemberChecksViewModel.Substitute("L/r ≤ (L/r)_lim", slenderness, c));

        Assert.Equal("M_{x,Sd}/M_{x,Rd} + L_{x}² f_{ck}", FormulaBlock.Braced("M_x,Sd/M_x,Rd + L_x² f_{ck}"));
    }
}
