using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Atalhos da folha da barra: duplo clique no desenho, na tabela de verificação e no Resumo do projeto.
public sealed class MemberSheetShortcutTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Table_drawing_and_summary_reach_the_sheet()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        Assert.NotNull(_s.Vm.Interaction.OpenMember);
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenMemberChecksAsync();
        Assert.NotNull(_s.Vm.MemberChecks!.OpenSheet);

        var opened = new List<int>();
        var summary = new ProjectSummaryViewModel(_s.L) { OpenMember = opened.Add };
        summary.Selected = new SummaryItemRow("", "Barra 7", "", "", 7, null);
        summary.OpenSelected();
        summary.Selected = new SummaryItemRow("", "Base", "", "", null, 3); // linha de nó: não é barra
        summary.OpenSelected();
        Assert.Equal([7], opened);
    }
}
