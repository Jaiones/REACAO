using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Janela Liberações (avaliação de 05/12, item 13): rígido, livre ou mola por grau de liberdade, em lote.</summary>
public sealed class ReleasesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ReleasesViewModel R => _s.Vm.Releases!;

    private async Task<int[]> Open(int count)
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Values.Where(m => m.ConnectionAtStart == EndConnection.Rigid
            && m.ConnectionAtEnd == EndConnection.Rigid).Take(count).Select(m => m.Id).ToArray();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.True(_s.Vm.Registry.Get("model.releases").IsAvailable);
        _s.Vm.Registry.Run("model.releases");
        return ids;
    }

    private static void Choice(ReleaseCell c, ReleaseMode m) => c.Mode = c.Modes.Single(x => x.Value == m);

    [Fact]
    public async Task Pin_releases_bending_at_both_ends_in_one_undo_step()
    {
        var ids = await Open(2);
        Assert.Equal(6, R.Rows.Count);
        Assert.All(R.Rows, r => Assert.Equal(ReleaseMode.Rigid, r.Start.Mode!.Value));

        Assert.Equal((ReleaseEnd.Rigid, ReleaseEnd.Rigid), (R.StartEnd, R.EndEnd));
        R.PinStartCommand.Execute(null);
        Assert.Equal((ReleaseEnd.Hinge, ReleaseEnd.Rigid), (R.StartEnd, R.EndEnd)); // o desenho acompanha
        R.PinCommand.Execute(null);
        Assert.Equal((ReleaseEnd.Hinge, ReleaseEnd.Hinge), (R.StartEnd, R.EndEnd));
        Assert.True(R.ApplyChanges());
        foreach (var id in ids)
        {
            var m = _s.Vm.Session.Document.Members[id];
            Assert.Equal(EndConnection.Pinned, m.ConnectionAtStart);
            Assert.Equal(EndConnection.Pinned, m.ConnectionAtEnd);
        }

        Assert.Equal("Desfazer: liberações de 2 barra(s)", _s.Vm.UndoDetail);
        _s.Vm.Undo();
        Assert.All(ids, id => Assert.Equal(EndConnection.Rigid, _s.Vm.Session.Document.Members[id].ConnectionAtEnd));
    }

    [Fact]
    public async Task Spring_needs_a_positive_stiffness_and_keeps_the_other_degrees()
    {
        var ids = await Open(1);
        var mz = R.Rows[5].End;
        mz.PickCommand.Execute(ReleaseMode.Spring); // botão com o desenho da mola
        Assert.Equal(ReleaseEnd.Spring, R.EndEnd);
        Assert.True(mz.IsSpring);
        mz.Text = "zero";
        Assert.False(R.ApplyChanges());
        Assert.Equal("A mola precisa de uma rigidez positiva (vírgula ou ponto decimal).", R.Error);

        mz.Text = "2500,5";
        Assert.True(R.ApplyChanges());
        var m = _s.Vm.Session.Document.Members[ids[0]];
        Assert.Equal(new EndConnection(Mz: 2500.5), m.ConnectionAtEnd);
        Assert.Equal(EndConnection.Rigid, m.ConnectionAtStart);
        Assert.Equal("2500,5", R.Rows[5].End.Text);
    }

    [Fact]
    public async Task Mixed_members_show_several_and_keep_their_own_values_for_untouched_degrees()
    {
        var ids = await Open(2);
        _s.Vm.Session.History.Execute(PropertyEdits.SetMembers([ids[0]], new MemberChanges { ConnectionAtStart = EndConnection.Pinned }));
        Assert.Null(R.Rows[5].Start.Mode);
        Assert.Equal(ReleaseMode.Rigid, R.Rows[0].Start.Mode!.Value);

        Choice(R.Rows[3].End, ReleaseMode.Free);
        Assert.True(R.ApplyChanges());
        var d = _s.Vm.Session.Document;
        Assert.Equal(EndConnection.Pinned, d.Members[ids[0]].ConnectionAtStart);
        Assert.Equal(EndConnection.Rigid, d.Members[ids[1]].ConnectionAtStart);
        Assert.All(ids, id => Assert.Equal(new EndConnection(Mx: 0), d.Members[id].ConnectionAtEnd));
    }
}
