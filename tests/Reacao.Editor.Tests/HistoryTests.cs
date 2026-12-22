using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

public class HistoryTests
{
    private static DocumentHistory Frame() => new(ModelBridge.FromModel(SampleModels.Frame()));

    [Fact]
    public void Undo_and_redo_walk_the_states_back_and_forth()
    {
        var h = Frame();
        var s0 = h.Current;
        Assert.True(h.Execute(ModelEdits.MoveNodes([2, 3], 0, 0, 0.5)));
        var s1 = h.Current;
        Assert.True(h.Execute(ModelEdits.DeleteMembers([2])));
        Assert.Equal("edit.deleteMembers", h.UndoCommand!.NameKey);

        Assert.True(h.Undo());
        Assert.Same(s1, h.Current);
        Assert.True(h.Undo());
        Assert.Same(s0, h.Current);
        Assert.False(h.CanUndo);
        Assert.Equal("edit.moveNodes", h.RedoCommand!.NameKey);

        Assert.True(h.Redo());
        Assert.Same(s1, h.Current);
        Assert.True(h.Redo());
        Assert.False(h.Current.Members.ContainsKey(2));
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void New_edit_after_undo_discards_redo()
    {
        var h = Frame();
        h.Execute(ModelEdits.MoveNodes([2], 1, 0, 0));
        h.Undo();
        h.Execute(ModelEdits.MoveNodes([3], 1, 0, 0));
        Assert.False(h.CanRedo);
    }

    [Fact]
    public void Edit_that_changes_nothing_is_not_recorded()
    {
        var h = Frame();
        var v = h.Version;
        Assert.False(h.Execute(ModelEdits.MoveNodes([2], 0, 0, 0)));
        Assert.False(h.Execute(ModelEdits.DeleteMembers([99])));
        Assert.False(h.CanUndo);
        Assert.Equal(v, h.Version);
    }

    [Fact]
    public void Transaction_merges_steps_and_cancel_restores()
    {
        var h = Frame();
        var start = h.Current;
        h.BeginTransaction("edit.dragNodes");
        for (var i = 0; i < 10; i++)
            h.Execute(ModelEdits.MoveNodes([2], 0.1, 0, 0));
        Assert.False(h.CanUndo);     // nada de desfazer no meio do arrasto
        Assert.True(h.Commit());
        Assert.Equal("edit.dragNodes", h.UndoCommand!.NameKey);
        Assert.Equal(1.0, h.Current.Nodes[2].X, 12);
        h.Undo();
        Assert.Same(start, h.Current);

        h.BeginTransaction("edit.dragNodes");
        h.Execute(ModelEdits.MoveNodes([2], 5, 0, 0));
        h.Cancel();
        Assert.Same(start, h.Current);
        Assert.False(h.CanUndo);
    }

    [Fact]
    public void Undoing_back_to_a_state_returns_its_version()
    {
        var h = Frame();
        var v0 = h.Version;
        h.Execute(ModelEdits.MoveNodes([2], 1, 0, 0));
        var v1 = h.Version;
        Assert.NotEqual(v0, v1);
        h.Undo();
        Assert.Equal(v0, h.Version);
        h.Redo();
        Assert.Equal(v1, h.Version);
    }

    [Fact]
    public void History_keeps_at_most_the_limit()
    {
        var h = Frame();
        for (var i = 0; i < DocumentHistory.MaxSteps + 20; i++)
            h.Execute(ModelEdits.MoveNodes([2], 0.01, 0, 0));
        var undone = 0;
        while (h.Undo())
            undone++;
        Assert.Equal(DocumentHistory.MaxSteps, undone);
    }

    [Fact]
    public void Tight_memory_drops_the_oldest_steps_but_keeps_the_newest_ones_exact()
    {
        var h = Frame();
        h.MemoryTight = () => true;
        for (var i = 0; i < 100; i++)
            h.Execute(ModelEdits.MoveNodes([2], 0.01, 0, 0));
        var last = h.Current;
        var undone = 0;
        while (h.Undo())
            undone++;
        Assert.InRange(undone, DocumentHistory.MinSteps, DocumentHistory.MinSteps + 5);
        Assert.Equal(100 - undone, h.Current.Nodes[2].X / 0.01 - SampleModels.Frame().GetNode(2).X / 0.01, 6);
        while (h.Redo()) { }
        Assert.Same(last, h.Current);
    }

    [Fact]
    public void Older_states_stay_untouched_when_editing()
    {
        var h = Frame();
        var before = h.Current;
        h.Execute(ModelEdits.SetSection([1, 2], SampleModels.Wsmall));
        Assert.Equal(SampleModels.W, before.Members[1].Section);
        Assert.Equal(SampleModels.Wsmall, h.Current.Members[1].Section);
        Assert.Same(before.Members[3], h.Current.Members[3]);   // o que não mudou é compartilhado
    }

    [Fact]
    public void Deleting_members_also_removes_their_loads_but_keeps_nodal_loads()
    {
        var h = Frame();
        h.Execute(ModelEdits.DeleteMembers([2]));
        var loads = h.Current.LoadCases[0].Loads;
        Assert.Single(loads);
        Assert.IsType<Reacao.Core.Model.NodalLoad>(loads[0]);
        Assert.Equal(4, h.Current.Nodes.Count);
    }
}
