using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Resumo do projeto numa tela só (Interface B), em arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public ProjectSummaryViewModel? ProjectSummary { get; private set; }

    public void OpenProjectSummary() => Track(OpenProjectSummaryAsync());

    public async Task OpenProjectSummaryAsync()
    {
        if (ProjectSummary?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(ProjectSummary))
        {
            ProjectSummary = new ProjectSummaryViewModel(_l)
            {
                Source = () =>
                {
                    var set = CurrentResults(); // atualizar depois de recalcular tira a marca de desatualizado
                    ShowsResultsOf(ProjectSummary!, set);
                    return (set, MemorialModel());
                },
                Builder = BuildMemorial,
                Work = this,
                SelectMember = id =>
                {
                    Interaction.Tool = ToolMode.Select;
                    Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: [id]);
                },
                OpenMember = id => Track(OpenMemberSheetAsync(id)),
                SelectNode = id =>
                {
                    Interaction.Tool = ToolMode.Select;
                    Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(nodes: [id]);
                },
            };
        }

        Dock.AddDocument(ProjectSummary);
        await ProjectSummary.RefreshAsync();
        ShowPendingGroups(ProjectSummary.PendingGroupsFound);
    }
}
