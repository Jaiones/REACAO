using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Abrir uma janela de edição e gravar sem mudar nada não muda o arquivo, e copiar, espelhar e dividir barras levam o que
/// é delas fora do registro da barra. O modelo é o da auditoria do arquivo (<see cref="FileRoundTripAuditTests.Full"/>),
/// com um registro de cada lista dos formatos 1 a 44. Achados que motivaram: a sapata piramidal perdia a rampa na
/// janela de Fundações, e qualquer edição tirava as lajes e os panos da camada.
/// </summary>
public sealed class EditWithoutChangeTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private string Json() => ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document));

    private StructuralModel Open()
    {
        var m = FileRoundTripAuditTests.Full();
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        return m;
    }

    private void Unchanged(string what, Action save)
    {
        var before = Json();
        save();
        Assert.True(before == Json(), $"{what}: gravar sem mudar nada mudou o arquivo.");
    }

    [Fact]
    public void Saving_every_window_without_changes_keeps_the_file()
    {
        var m = Open();
        var column = m.Reinforcements[0].Member;
        var all = _s.Vm.Session.Document.Members.Keys.ToList();
        foreach (var members in new[] { (IReadOnlyList<int>)[column], all })
        {
            Unchanged("liberações", () =>
            {
                _s.Vm.Interaction.Selection = SelectionSet.Of(members: members);
                _s.Vm.Registry.Run("model.releases");
                Assert.True(_s.Vm.Releases!.ApplyChanges());
            });
            Unchanged("tipo de barra", () =>
            {
                _s.Vm.Interaction.Selection = SelectionSet.Of(members: members);
                _s.Vm.Dock.Properties.ShowMemberDesignCommand.Execute(null);
                Assert.True(_s.Vm.MemberDesign!.ApplyChanges());
            });
        }

        Unchanged("sismo", () =>
        {
            _s.Vm.Registry.Run("loads.seismic");
            var v = _s.Vm.Seismic!;
            v.EditCommand.Execute(v.Cases[0]);
            v.SaveCommand.Execute(null);
        });
        Unchanged("fundação", () =>
        {
            _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [m.Foundations[0].Columns[0].Node] };
            _s.Vm.Registry.Run("model.foundations");
            _s.Vm.Foundations!.SaveCommand.Execute(null);
            Assert.Equal("", _s.Vm.Foundations.Error);
        });
        Unchanged("configurações do concreto", () =>
        {
            _s.Vm.OpenConcreteSettings();
            _s.Vm.ConcreteModule!.ApplySettingsCommand.Execute(null);
        });

        _s.Vm.Registry.Run("model.connections");
        var c = _s.Vm.Connections!;
        Assert.Contains(m.Connections, x => x is not GenericConnection);
        foreach (var row in c.Rows.ToList())
        {
            Unchanged($"ligação {row.Id}", () =>
            {
                c.Selected = row;
                if (_s.Vm.Session.Document.Connections.Single(x => x.Id == row.Id) is not GenericConnection)
                    c.ApplyCommand.Execute(null);
                for (var i = 0; i < c.Operations.Count; i++)
                {
                    c.SelectedOperation = i;
                    c.ApplyOperationCommand.Execute(null);
                    Assert.Equal("", c.Error);
                }
            });
        }
    }

    [Fact]
    public void Splitting_a_member_hands_each_part_what_belongs_to_it()
    {
        var m = Open();
        var doc = _s.Vm.Session.Document;
        var id = m.Reinforcements[0].Member; // pilar com armadura, peça de madeira, grupo, camada e ligações nas duas pontas
        var col = doc.Members[id];
        var mid = new Vec3((col.Start.X + col.End.X) / 2, (col.Start.Y + col.End.Y) / 2, (col.Start.Z + col.End.Z) / 2);
        Assert.Contains(doc.Connections, x => x.Node == col.End.Id && (x.SupportingMember == id || x.SupportedMember == id));

        // Uma barra desenhada atravessando o pilar divide-o no cruzamento.
        _s.Vm.Session.History.Execute(DrawEdits.AddMember(mid + new Vec3(-1, 0, 0), mid + new Vec3(1, 0, 0), col.Section, col.Material, nodeAtCrossings: true));
        var d = _s.Vm.Session.Document;
        var part = d.Members.Values.Single(x => x.Id != id && x.End.Id == col.End.Id && x.Start.Id == d.Members[id].End.Id).Id;

        Assert.Equal([id, part], d.Reinforcements.Select(r => r.Member).Order());
        Assert.Equal([id, part], d.TimberBuiltUps.Select(r => r.Member).Order());
        Assert.Contains(part, d.MemberGroups.Single(g => g.Members.Contains(id)).Members);
        Assert.True(d.LayerAssignments.ContainsKey((LayerTarget.Member, part)));
        foreach (var c in d.Connections)
        {
            var members = new[] { c.SupportingMember, c.SupportedMember }.Where(x => x > 0).Select(x => d.Members[x]);
            Assert.All(members, x => Assert.True(x.Start.Id == c.Node || x.End.Id == c.Node, $"Ligação {c.Id}: barra {x.Id} não chega ao nó {c.Node}."));
        }

        Assert.All(d.TimberJoints, j => Assert.All(j.Members, x => Assert.Contains(j.Node, new[] { d.Members[x].Start.Id, d.Members[x].End.Id })));
        var json = Json();
        Assert.Equal(json, ModelFile.ToJson(ModelFile.FromJson(json)));
    }

    [Fact]
    public void Copy_and_mirror_take_what_belongs_to_the_member_and_the_slab()
    {
        var m = Open();
        var doc = _s.Vm.Session.Document;
        var id = m.Reinforcements[0].Member;
        var plate = doc.Plates.Values.First();
        var center = plate.Outline.Aggregate(Vector3.Zero, (a, p) => a + p) * (1.0 / plate.Outline.Count);
        Vector3 Toward(Vector3 p, double f) => center + (p - center) * f;
        var region = new SlabRegion(SlabRegionKind.Solid, plate.Outline.Select(p => Toward(p, 0.2)).ToList()) { Thickness = 0.3 };
        var tendon = new SlabTendon("C1", [Toward(plate.Outline[0], 0.5), Toward(plate.Outline[2], 0.5)], [0, 0], 150, m.LoadCases[0].Name) { Area = 1e-4 };
        _s.Vm.Session.History.Execute(new EditCommand("test", x => x with
        {
            Plates = x.Plates.SetItem(plate.Id, plate with { Regions = [region], Tendons = [tendon] }),
        }));

        var up = new Vec3(0, 0, 50);
        _s.Vm.Session.History.Execute(DrawEdits.Copy(SelectionSet.Empty with { Members = [id], Plates = [plate.Id] }, up));
        var d = _s.Vm.Session.Document;
        var member = d.Members.Keys.Max();
        var copy = d.Plates[d.Plates.Keys.Max()];
        Assert.True(d.LayerAssignments.ContainsKey((LayerTarget.Member, member)));
        Assert.Contains(d.Reinforcements, r => r.Member == member);
        Assert.Contains(d.TimberBuiltUps, r => r.Member == member);
        Assert.True(d.LayerAssignments.ContainsKey((LayerTarget.Plate, copy.Id)));
        Assert.Contains(d.SlabReinforcements, r => r.Plate == copy.Id);
        Assert.Equal(region.Outline[0].Z + 50, copy.Regions![0].Outline[0].Z, 6);
        Assert.Equal(tendon.Path[1].Z + 50, copy.Tendons![0].Path[1].Z, 6);
        Assert.Empty(copy.Validate());

        // Espelho: a região e o cabo seguem o espelho e a laje continua válida.
        _s.Vm.Session.History.Execute(DrawEdits.Mirror(SelectionSet.Empty with { Plates = [plate.Id] }, new Vec3(center.X + 10, 0, 0), new Vec3(1, 0, 0)));
        var mirrored = _s.Vm.Session.Document.Plates[_s.Vm.Session.Document.Plates.Keys.Max()];
        Assert.Equal(2 * (center.X + 10) - tendon.Path[0].X, mirrored.Tendons![0].Path[0].X, 6);
        Assert.Empty(mirrored.Validate());

        // Mover leva a laje inteira.
        _s.Vm.Session.History.Execute(DrawEdits.Move(SelectionSet.Empty with { Plates = [plate.Id] }, new Vec3(0, 0, 1)));
        Assert.Empty(_s.Vm.Session.Document.Plates[plate.Id].Validate());
        var json = Json();
        Assert.Equal(json, ModelFile.ToJson(ModelFile.FromJson(json)));
    }
}
