using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Tela Alinhar vigas: lista, escolha, edição e desfazer.</summary>
public sealed class AlignBeamsScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void The_screen_lists_the_kinked_line_aligns_it_and_undoes_in_one_step()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        var beam = Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.15, 0.30));
        var nodes = Enumerable.Range(0, 3).Select(i => m.AddNode(i + 1, 5 * i, 0, 3)).ToList();
        for (var i = 0; i < 2; i++)
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, c30)
            {
                Design = new MemberDesign { Role = MemberRole.Beam }, OffsetAtEnd = new(0, i == 0 ? 0.10 : 0, 0),
            });
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        Assert.True(_s.Vm.Registry.Run("model.alignBeams"));
        var vm = _s.Vm.AlignBeams!;
        var row = Assert.Single(vm.Lines);
        Assert.Contains("10,0", row.Moves);
        vm.ShowCommand.Execute(row);
        Assert.Equal([1, 2], _s.Vm.Interaction.Selection.Members.Order());

        row.Chosen = false;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(0.10, _s.Vm.Session.Document.Members[1].OffsetAtEnd.Y, 9); // nada marcado
        row.Chosen = true;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(0, _s.Vm.Session.Document.Members[1].OffsetAtEnd.Y, 9);
        Assert.False(vm.HasLines);
        Assert.Contains("1 linha", vm.Message);

        _s.Vm.Session.History.Undo();
        Assert.Single(vm.Lines); // volta, na tela também
    }
}
