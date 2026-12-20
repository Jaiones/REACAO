using Reacao.App.ViewModels.Panes;
using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Painel Mensagens (pedido do João, 20/12): as observações repetidas por combinação (barras desligadas de cada ELS)
// viram uma linha com a contagem, que abre e fecha com um clique; erros e avisos continuam em cima.
public sealed class MessageGroupsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Repeated_notes_collapse_into_one_expandable_row()
    {
        var pane = new MessagesPaneViewModel(_s.L);
        var notes = Enumerable.Range(53, 6).Select(i => new ResultMessage(MessageSeverity.Note, "BARRAS_DESLIGADAS",
            $"ELS-R {i}: Barras desligadas por não resistirem ao esforço: 41, {i}.",
            [new EntityRef(EntityKind.Member, 41), new EntityRef(EntityKind.Member, i)]));
        var warning = new ResultMessage(MessageSeverity.Warning, "X", "Aviso de verdade.", []);
        pane.Show([.. notes, warning]);

        Assert.Equal(2, pane.Rows.Count);
        Assert.Equal("Aviso de verdade.", pane.Rows[0].Text);
        var group = pane.Rows[1];
        Assert.True(group.IsGroup);
        Assert.Equal("▸ Barras desligadas por não resistirem ao esforço — em 6 casos ou combinações (clique para ver)", group.Text);
        Assert.Equal(7, group.Entities.Count); // 41 uma vez e as seis outras

        pane.ActivateCommand.Execute(group);
        Assert.Equal(8, pane.Rows.Count);
        Assert.All(pane.Rows.Skip(2), r => Assert.True(r.IsChild));
        pane.ActivateCommand.Execute(pane.Rows[1]);
        Assert.Equal(2, pane.Rows.Count);
    }

    [Fact]
    public void Few_messages_stay_as_they_are()
    {
        var pane = new MessagesPaneViewModel(_s.L);
        pane.Show([new(MessageSeverity.Note, "A", "C1: algo: 1.", []), new(MessageSeverity.Note, "A", "C2: algo: 2.", [])]);
        Assert.Equal(["C1: algo: 1.", "C2: algo: 2."], pane.Rows.Select(r => r.Text));
    }
}
