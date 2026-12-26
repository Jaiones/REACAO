using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Grupos de barras do usuário (pedido do João, 20/12): mudar uma barra do grupo muda as outras. Só edição; nada de cálculo.</summary>
public sealed class MemberGroupEditsTests
{
    private static DocumentHistory Portico() => new(ModelBridge.FromModel(SampleModels.Frame()));

    private static EditCommand Change(int id, Func<Member, Member> f) =>
        new("edit.test", d => d with { Members = d.Members.SetItem(id, f(d.Members[id])) });

    [Fact]
    public void Change_in_one_member_goes_to_the_group_and_not_outside()
    {
        var h = Portico(); // pilares 1 e 3, viga 2
        Assert.True(h.Execute(MemberGroupEdits.Create("Pilares", [1, 3])));
        Assert.Equal("Pilares", MemberGroupEdits.GroupOf(h.Current, 3)!.Name);

        var beam = h.Current.Members[2].Section;
        var column = h.Current.Members[1];
        h.Execute(Change(3, m => m.With(section: beam with { Name = "W 310 x 52" }, rollAngle: Math.PI / 2,
            connectionAtStart: EndConnection.Pinned)));
        var m1 = h.Current.Members[1];
        Assert.Equal("W 310 x 52", m1.Section.Name);
        Assert.Equal(Math.PI / 2, m1.RollAngle);
        Assert.Equal(EndConnection.Pinned, m1.ConnectionAtStart);
        Assert.Equal((column.Start, column.End), (m1.Start, m1.End)); // os nós são da barra
        Assert.Equal(beam, h.Current.Members[2].Section); // fora do grupo
        // Um passo só: desfazer volta as duas.
        h.Undo();
        Assert.Equal(column.Section, h.Current.Members[3].Section);
        Assert.Equal(column.Section, h.Current.Members[1].Section);
    }

    // Prédio de Paiva (26/12): 54 vigas de um vão com nome próprio no arquivo; a primeira edição apagava os grupos delas e
    // deixava o cálculo desatualizado.
    [Fact]
    public void Named_single_member_group_survives_other_edits()
    {
        var h = new DocumentHistory(ModelBridge.FromModel(SampleModels.Frame()) with { MemberGroups = [new("V1", [2])] });
        var groups = h.Current.MemberGroups;
        h.Execute(Change(1, m => m.With(rollAngle: Math.PI / 2)));
        Assert.Same(groups, h.Current.MemberGroups);
        h.Execute(MemberGroupEdits.Create("Pilares", [1, 3]));
        Assert.Equal(["V1", "Pilares"], h.Current.MemberGroups.Select(g => g.Name));
        h.Execute(new EditCommand("edit.test", d => d with { Members = d.Members.Remove(2) }));
        Assert.Equal(["Pilares"], h.Current.MemberGroups.Select(g => g.Name));
    }

    [Fact]
    public void Group_starts_with_the_first_member_and_falls_apart_below_two()
    {
        var h = Portico();
        h.Execute(MemberGroupEdits.Create("Tudo", [2, 1]));
        Assert.Equal(h.Current.Members[2].Section, h.Current.Members[1].Section); // toma as propriedades da primeira
        Assert.False(h.Execute(MemberGroupEdits.Create("Só uma", [3])));

        h.Execute(new EditCommand("edit.test", d => d with { Members = d.Members.Remove(2) }));
        Assert.Empty(h.Current.MemberGroups); // sobrou uma barra: o grupo some

        h.Undo();
        Assert.True(h.Execute(MemberGroupEdits.Remove("Tudo")));
        Assert.Empty(h.Current.MemberGroups);
    }

    [Fact]
    public void Group_of_one_member_is_the_piece_name_and_stays()
    {
        // Viga de um trecho com nome (V103), como a frente Concreto gravou no arquivo do Paiva: o grupo de uma barra fica.
        var h = Portico();
        h.Execute(new EditCommand("edit.test", d => d with { MemberGroups = [new MemberGroup("V103", [3])] }));
        h.Execute(new EditCommand("edit.test", d => d with { Members = d.Members.Remove(2) }));
        Assert.Equal("V103", Assert.Single(h.Current.MemberGroups).Name);
        h.Execute(new EditCommand("edit.test", d => d with { Members = d.Members.Remove(3) }));
        Assert.Empty(h.Current.MemberGroups); // a barra saiu: o nome vai junto
    }
}
