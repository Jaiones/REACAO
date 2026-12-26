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
                () => new[] { MemberChecks, ConcreteChecks, TimberChecks }.Where(c => c is not null).SelectMany(c => c!.Rows.Select(r => r.Result)).ToList(), id => Registry.Run(id));
            Session.Changed += (_, _) => ProjectSteps.Refresh();
        }

        ProjectSteps.Refresh();
        Dock.AddDocument(ProjectSteps);
    }
}
