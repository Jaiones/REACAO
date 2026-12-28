using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Ficha da trilha no concreto: a tela "Concreto NBR 6118" usa ConcreteMemberDesigner.Sheet (mesmo formato do
// CheckSheet do aço) e mostra no cabeçalho f_ck, f_yk, CAA, c_nom e A_s,adot. Modelo igual ao de ConcreteTabsTests
// (viga biapoiada 20 × 50 de 6 m com 20 kN/m: Md = qL²/8 = 90 kN·m; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class ConcreteSheetTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 5, 0);
        m.AddNode(4, 0, 5, 3);
        m.AddNode(5, 0, 8, 0);
        m.AddNode(6, 6, 8, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), new RectangleSection(0.25, 0.25).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(3, m.GetNode(5), m.GetNode(6), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam, ExcludeFromDesign = true } });
        foreach (var (a, b) in new[] { (1, 2), (5, 6) })
        {
            m.AddSupport(new Support(m.GetNode(a), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(b), [false, true, true, true, false, false]));
        }

        m.AddSupport(new Support(m.GetNode(3), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        q.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -20));
        q.Add(new NodalLoad(m.GetNode(4), Fz: -100));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Concrete_sheet_header_shows_materials_cover_and_adopted_bars()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConcreteChecks!;

        vm.Selected = vm.Rows.Single(r => r.Member == 1);

        Assert.Contains(vm.SheetHeader, h => h.Label == "Norma" && h.Value.Contains("6118", StringComparison.Ordinal));
        Assert.Contains(vm.SheetHeader, h => h.Label == "f_ck" && h.Value == "30 MPa");
        Assert.Contains(vm.SheetHeader, h => h.Label == "f_yk" && h.Value == "500 MPa");
        Assert.Contains(vm.SheetHeader, h => h.Label == "A_s,adot" && h.Value.Contains('φ'));
        Assert.DoesNotContain(vm.SheetHeader, h => h.Label == "L_b,sup");
    }

    [Fact]
    public async Task Double_click_on_a_beam_opens_the_element_in_the_concrete_module()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConcreteChecks!;
        Assert.Null(_s.Vm.MemberChecks?.OpenElement); // só a tela do concreto

        vm.OpenElement!(3);

        Assert.Equal(_s.Vm.ConcreteModule!.SelectedMember!.IsColumn ? 0 : 1, _s.Vm.ConcreteModule!.TabIndex);
        Assert.Equal(3, _s.Vm.ConcreteModule.SelectedMember!.Id);
    }
}
