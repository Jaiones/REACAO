using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Tela para declarar o par de contraventamento (issue #101), nas Propriedades das duas barras.</summary>
public sealed class BracingPairScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Two_ties_selected_offer_the_pair_and_one_of_them_offers_to_remove_it()
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Keys.Take(2).ToList();
        _s.Vm.Session.History.Execute(MemberKinds.Set(ids, MemberKind.Bracing));
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);

        // Outras ações do inspetor (cargas das barras, por exemplo) podem aparecer junto: pega a do par.
        var add = _s.Vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Action == "Declarar par");
        add.RunCommand.Execute(null);
        Assert.Contains(_s.Vm.Session.Document.BracingPairs, p => p.Contains(ids[0]) && p.Contains(ids[1])); // além dos 4 pares do exemplo

        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[1]]);
        var remove = _s.Vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Value.StartsWith("barras "));
        Assert.Equal($"barras {ids[0]} e {ids[1]}", remove.Value);
        bool NewPair() => _s.Vm.Session.Document.BracingPairs.Any(p => p.Contains(ids[0]) && p.Contains(ids[1]));
        remove.RunCommand.Execute(null);
        Assert.False(NewPair());
        Assert.Equal(4, _s.Vm.Session.Document.BracingPairs.Count); // os do exemplo ficam
        _s.Vm.Registry.Run("edit.undo");
        Assert.True(NewPair());

        // Uma barra de pórtico com um tirante: sem o botão.
        var frame = _s.Vm.Session.Document.Members.Values.First(m => m.Behavior != Reacao.Core.Model.MemberBehavior.Truss).Id;
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [frame, ids[0]]);
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f is ActionField { Action: "Declarar par" });
    }

    [Fact]
    public void Two_compressed_diagonals_drawn_by_hand_are_joined_at_the_crossing()
    {
        _s.Vm.Registry.Run("file.new");
        var sec = new Section("L 50x5", 4.8e-4, 1.1e-7, 1.1e-7, 4e-10);
        var mat = new Material("A36", 200e6, 78.5, 250e3);
        var h = _s.Vm.Session.History;
        h.Execute(DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(4, 0, 3), sec, mat, MemberKind.Truss));
        h.Execute(DrawEdits.AddMember(new Vec3(4, 0, 0), new Vec3(0, 0, 3), sec, mat, MemberKind.Truss));
        var ids = _s.Vm.Session.Document.Members.Keys.ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);

        var join = _s.Vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Action == "Ligar no cruzamento");
        join.RunCommand.Execute(null);
        var d = _s.Vm.Session.Document;
        Assert.Equal(4, d.Members.Count); // cada diagonal em dois trechos
        Assert.Contains(d.Nodes.Values, n => Math.Abs(n.X - 2) < 1e-6 && Math.Abs(n.Z - 1.5) < 1e-6);
        Assert.Equal("edit.bracingJoin", h.UndoCommand?.NameKey);

        // Tirantes só de tração não se ligam: sem o botão.
        _s.Vm.Registry.Run("edit.undo");
        h.Execute(MemberKinds.Set(ids, MemberKind.Bracing));
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f is ActionField { Action: "Ligar no cruzamento" });
    }
}
