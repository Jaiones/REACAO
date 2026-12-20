using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Janela do módulo Concreto (itens 5 e 6 do João): configurações gravadas nos critérios de concreto e aba Elemento
// com armaduras editáveis. Viga biapoiada 20 × 50 de 6 m com 20 kN/m: Md = qL²/8 = 90 kN·m
// (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class ConcreteModuleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Commands_are_registered()
    {
        Assert.True(_s.Vm.Registry.TryGet("criteria.concrete", out _));
        Assert.True(_s.Vm.Registry.TryGet("design.concreteElement", out _));
    }

    [Fact]
    public void Element_tab_details_beam_and_accepts_edited_bars()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;

        Assert.True(vm.IsBeam);
        Assert.NotNull(vm.Detail);
        Assert.NotEmpty(vm.Bars);
        Assert.Contains(vm.Checks, c => c.Title.Length > 0);
        var auto = vm.Detail!.Bottom;

        vm.BottomCount = "2";
        vm.BottomDiameter = "8";
        vm.ApplyBarsCommand.Execute(null);

        // 2 φ8 (1,0 cm²) não cobre os 90 kN·m: a verificação da armadura inferior falha.
        Assert.Equal(new AdoptedBars(2, 0.008), vm.Detail!.Bottom);
        Assert.Contains(vm.Checks, c => !c.Ok);

        vm.AutoBarsCommand.Execute(null);
        Assert.Equal(auto, vm.Detail!.Bottom);
    }

    [Fact]
    public void Settings_are_written_to_concrete_criteria()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        Assert.Equal(1, vm.TabIndex);

        vm.LinkCriteriaCommand.Execute(null);
        vm.Cover = "35";
        vm.Aggregate = "25";
        vm.ApplySettingsCommand.Execute(null);

        var doc = _s.Vm.Session.Document;
        Assert.NotEmpty(ConcreteSettingsEdits.Criteria(doc));
        Assert.Equal("0.035", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Cover));
        Assert.Equal("0.025", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Aggregate));
    }
}
