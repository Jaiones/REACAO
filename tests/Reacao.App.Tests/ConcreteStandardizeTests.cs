using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Tela da padronização das armaduras por grupo (ConcreteMemberDesigner.Standardize, #923; contas no StandardizeTests do
// Codes). Duas vigas biapoiadas 20 × 50 de 6 m, com 15 e 16 kN/m: Md = qL²/8 = 67,5 e 72 kN·m (Martha, Análise de
// Estruturas, 2. ed., 2017, cap. 3), armaduras próximas, um grupo só.
public sealed class ConcreteStandardizeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        var q = new LoadCase("Q");
        for (var i = 0; i < 2; i++)
        {
            m.AddNode(2 * i + 1, 0, 5 * i, 0);
            m.AddNode(2 * i + 2, 6, 5 * i, 0);
            var b = m.AddMember(new Member(i + 1, m.GetNode(2 * i + 1), m.GetNode(2 * i + 2), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddSupport(new Support(m.GetNode(2 * i + 1), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(2 * i + 2), [false, true, true, true, false, false]));
            q.Add(new MemberUniformLoad(b, LoadDirection.GlobalZ, i == 0 ? -15 : -16));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Standardization_shows_groups_and_steel_and_saves_only_when_asked()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;

        vm.StandardSpread = "abc";
        vm.StandardizeCommand.Execute(null);
        Assert.False(vm.CanApplyStandard);

        vm.StandardSpread = "25";
        vm.StandardizeCommand.Execute(null);
        var group = Assert.Single(vm.StandardGroups);
        Assert.Equal((2, "1, 2"), (group.Count, group.Ids));
        Assert.Contains("1 grupo(s)", vm.StandardText, StringComparison.Ordinal);
        Assert.True(vm.CanApplyStandard);
        Assert.Empty(_s.Vm.Session.Document.Reinforcements);   // só mostra

        var beforeStandard = _s.Vm.Session.History.Current;
        vm.ApplyStandardCommand.Execute(null);
        var standard = _s.Vm.Session.History.Current;
        Assert.True(_s.Vm.Session.History.Undo());
        Assert.Same(beforeStandard, _s.Vm.Session.History.Current); // um passo só
        Assert.True(_s.Vm.Session.History.Redo());
        Assert.Same(standard, _s.Vm.Session.History.Current);
        var a = ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!;
        var b = ReinforcementEdits.Of(_s.Vm.Session.Document, 2)!;
        Assert.Equal(a.Bottom, b.Bottom);
        Assert.Equal(a.Stirrups, b.Stirrups);
        Assert.False(vm.CanApplyStandard);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Reinforcements);
    }
}
