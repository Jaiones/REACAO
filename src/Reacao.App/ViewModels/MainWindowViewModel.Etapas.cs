using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// "O que falta" no projeto: etapas com o estado e o botão para a tela certa. Arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public ProjectStepsViewModel? ProjectSteps { get; private set; }

    public void OpenProjectSteps()
    {
        if (ProjectSteps is null)
        {
            ProjectSteps = new ProjectStepsViewModel(_l, () => Session.Document, () => Results,
                () => MemberChecks is { Rows.Count: > 0 } || ConcreteChecks is not null || TimberChecks is not null, id => Registry.Run(id));
            Session.Changed += (_, _) => ProjectSteps.Refresh();
        }

        ProjectSteps.Refresh();
        Dock.AddDocument(ProjectSteps);
    }
}
