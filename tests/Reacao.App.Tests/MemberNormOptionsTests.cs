using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Aba Norma da janela Tipo de barra: campos do critério de concreto e de madeira gravados só na barra.
public sealed class MemberNormOptionsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Concrete_fields_are_set_on_the_member_and_cleared_back_to_the_criterion()
    {
        await _s.Vm.OpenExampleAsync();
        foreach (var mat in _s.Vm.Session.Document.MaterialsInUse.ToList())
            _s.Vm.Session.History.Execute(MaterialEdits.SetKind(mat, MaterialKind.Steel));
        var ids = _s.Vm.Session.Document.Members.Keys.ToList();
        _s.Vm.Session.History.Execute(CriterionEdits.LinkByRole(ids, [MaterialKind.Steel]));

        // Aço: os campos da NBR 8800 ou da NBR 14762 que as outras abas não têm.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[0]]);
        _s.Vm.OpenMemberDesign();
        var w = _s.Vm.MemberDesign!;
        Assert.True(w.HasNormOptions);
        Assert.StartsWith("ABNT NBR", w.NormTitle, StringComparison.Ordinal);

        // Concreto ligado pelo tipo: a aba traz a agressividade e o cobrimento da NBR 6118.
        foreach (var mat in _s.Vm.Session.Document.MaterialsInUse.ToList())
            _s.Vm.Session.History.Execute(MaterialEdits.SetKind(mat, MaterialKind.CastInPlaceConcrete));
        _s.Vm.Session.History.Execute(CriterionEdits.LinkByRole(ids, [MaterialKind.CastInPlaceConcrete]));
        _s.Vm.OpenMemberDesign();
        Assert.True(w.HasNormOptions);
        Assert.True(w.OptionsLinked);
        var exposure = w.NormOptions.OfType<DesignText>().First(t => t.Label.StartsWith("Classe de agressividade", StringComparison.Ordinal));
        Assert.DoesNotContain(w.NormOptions.OfType<DesignText>(), t => t.Label.StartsWith("Comprimento equivalente", StringComparison.Ordinal)); // é do MemberDesign

        exposure.Text = "0";
        w.ApplyOptionsCommand.Execute(null);
        Assert.NotEmpty(w.Error);
        exposure.Text = "3";
        w.ApplyOptionsCommand.Execute(null);
        Assert.Equal("", w.Error);
        var member = _s.Vm.Session.Document.Members[ids[0]];
        Assert.Equal("3", member.Criterion!.Options![ConcreteCriteriaKeys.Exposure]);
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        Assert.Equal("3", model.EffectiveDesignOptions(model.GetMember(ids[0]))[ConcreteCriteriaKeys.Exposure]);
        Assert.Null(_s.Vm.Session.Document.Members[ids[1]].Criterion!.Options); // só na barra escolhida

        // Vazio volta ao critério; um passo do desfazer por aplicação.
        _s.Vm.OpenMemberDesign();
        w.NormOptions.OfType<DesignText>().First(t => t.Label.StartsWith("Classe de agressividade", StringComparison.Ordinal)).Text = "";
        w.ApplyOptionsCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Members[ids[0]].Criterion!.Options);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal("3", _s.Vm.Session.Document.Members[ids[0]].Criterion!.Options![ConcreteCriteriaKeys.Exposure]);
    }

    // A categoria de fadiga, a flecha horizontal e a esbeltez da viga de aço só entravam pelo arquivo ou pelo assistente.
    [Fact]
    public async Task Steel_beam_fields_are_set_on_the_member()
    {
        await _s.Vm.OpenExampleAsync();
        foreach (var mat in _s.Vm.Session.Document.MaterialsInUse.ToList())
            _s.Vm.Session.History.Execute(MaterialEdits.SetKind(mat, MaterialKind.Steel));
        var ids = _s.Vm.Session.Document.Members.Keys.ToList();
        _s.Vm.Session.History.Execute(CriterionEdits.LinkByRole(ids, [MaterialKind.Steel]));
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var beam = _s.Vm.Session.Document.Members.Values.First(m => model.EffectiveDesign(model.GetMember(m.Id)).Role is MemberRole.Beam or MemberRole.Generic
            && SteelMemberDesigner.CodeOf(m.Section) == SteelDesignCode.Nbr8800).Id;
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [beam]);
        _s.Vm.OpenMemberDesign();
        var w = _s.Vm.MemberDesign!;
        DesignText Row(string label) => w.NormOptions.OfType<DesignText>().Single(t => t.Label.StartsWith(label, StringComparison.Ordinal));
        Row("Fadiga: categoria").Text = "Z";
        w.ApplyOptionsCommand.Execute(null);
        Assert.NotEmpty(w.Error);
        Row("Fadiga: categoria").Text = "e'";
        Row("Fadiga: ciclos").Text = "500000";
        Row("Flecha horizontal").Text = "500";
        w.ApplyOptionsCommand.Execute(null);
        Assert.Equal("", w.Error);
        var options = _s.Vm.Session.Document.Members[beam].Criterion!.Options!;
        Assert.Equal(("E'", "500000", "500"), (options[FatigueKeys.Category], options[FatigueKeys.Cycles], options[DeflectionKeys.HorizontalRatio]));
        Assert.Contains(w.NormOptions.OfType<DesignText>(), t => t.Label.StartsWith("Esbeltez", StringComparison.Ordinal));
    }
}
