using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Critérios de projeto por tipo de barra na tela (roadmap 4.2c; formato 14, ADR 0058).</summary>
public sealed class DesignCriteriaScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Members_link_by_type_inherit_adjust_and_go_back_to_the_criterion()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.analysis");
        var criteria = _s.Vm.Criteria!;
        // Os materiais do exemplo não dizem o tipo; marcados como aço, as barras ficam sem critério até o botão do tipo.
        Assert.Equal(0, criteria.UnlinkedSteel);
        foreach (var mat in _s.Vm.Session.Document.MaterialsInUse.ToList())
            _s.Vm.Session.History.Execute(MaterialEdits.SetKind(mat, Reacao.Core.Model.MaterialKind.Steel));
        Assert.Equal(_s.Vm.Session.Document.Members.Count, criteria.UnlinkedSteel);
        criteria.LinkSteelByRoleCommand.Execute(null);
        Assert.Equal(0, criteria.UnlinkedSteel);
        Assert.NotEmpty(criteria.SteelCriteria);
        Assert.All(criteria.SteelCriteria, r => Assert.False(r.CanRemove)); // todos com barras

        // Duas barras do mesmo critério na janela Tipo de barra.
        var doc = _s.Vm.Session.Document;
        var group = doc.Members.Values.GroupBy(m => m.Criterion!.Name).First(g => g.Count() >= 2);
        var ids = group.Take(2).Select(m => m.Id).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        _s.Vm.OpenMemberDesign();
        var w = _s.Vm.MemberDesign!;
        Assert.Equal(group.Key, w.Criterion!.Value);
        Assert.True(w.IsLinked);

        // Ajuste só na primeira barra: a flecha total vira L/400.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[0]]);
        _s.Vm.OpenMemberDesign();
        w.SelectedTab = 3; // aba Flecha: aplicar vale para a aba aberta
        w.Deflection[0].Text = "400";
        Assert.True(w.ApplyChanges());
        Assert.Contains("deflection.total.ratio", _s.Vm.Session.Document.Members[ids[0]].Criterion!.Own!);
        Assert.Equal("Do critério, menos o que é só nesta barra: flecha total.", w.CriterionText);

        // Duplicar: a barra vai para a cópia; gravar nela não mexe na outra barra.
        w.DuplicateCriterionCommand.Execute(null);
        var copy = _s.Vm.Session.Document.Members[ids[0]].Criterion!.Name;
        Assert.Equal(group.Key + " (2)", copy);
        w.SaveToCriterionCommand.Execute(null);
        doc = _s.Vm.Session.Document;
        Assert.Equal(400, CriterionEdits.Effective(doc, doc.Members[ids[0]]).Deflection!.Total!.Ratio);
        Assert.NotEqual(400, CriterionEdits.Effective(doc, doc.Members[ids[1]]).Deflection?.Total?.Ratio);

        // Voltar a outra barra ao critério depois de um ajuste.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[1]]);
        _s.Vm.OpenMemberDesign();
        w.SelectedTab = 3;
        w.Deflection[0].Text = "500";
        Assert.True(w.ApplyChanges());
        Assert.True(w.HasOwn);
        w.ResetToCriterionCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Members[ids[1]].Criterion!.Own);

        // Excluir na Configuração: só o critério sem barras.
        var original = criteria.SteelCriteria.Single(r => r.Name == group.Key);
        Assert.False(original.RemoveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Concrete_and_timber_criteria_are_listed_linked_by_type_and_removed_when_unused()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.analysis");
        var criteria = _s.Vm.Criteria!;
        var mats = _s.Vm.Session.Document.MaterialsInUse.ToList();
        Assert.True(mats.Count >= 1);
        // Todos de concreto: as barras vão para "Concreto, <tipo>"; depois de madeira, para "Madeira, <tipo>".
        foreach (var mat in mats)
            _s.Vm.Session.History.Execute(MaterialEdits.SetKind(mat, Reacao.Core.Model.MaterialKind.CastInPlaceConcrete));
        Assert.Equal(_s.Vm.Session.Document.Members.Count, criteria.UnlinkedConcrete);
        Assert.Equal(0, criteria.UnlinkedSteel);
        criteria.LinkConcreteByRoleCommand.Execute(null);
        Assert.Equal(0, criteria.UnlinkedConcrete);
        Assert.NotEmpty(criteria.ConcreteCriteria);
        Assert.All(criteria.ConcreteCriteria, r => Assert.StartsWith("Concreto, ", r.Name));
        Assert.Empty(criteria.SteelCriteria);

        var first = criteria.ConcreteCriteria[0];
        first.DuplicateCommand.Execute(null);
        var copy = criteria.ConcreteCriteria.Single(r => r.Name == first.Name + " (2)");
        Assert.True(copy.CanRemove);
        copy.RemoveCommand.Execute(null);
        Assert.DoesNotContain(criteria.ConcreteCriteria, r => r.Name == copy.Name);

        Assert.Equal(Reacao.Catalogs.Materials.TimberClasses.All.Count, criteria.TimberMaterials.Count); // folhosas D20–D60 e coníferas C14–C50
        Assert.Equal(0, criteria.UnlinkedTimber);
    }
}
