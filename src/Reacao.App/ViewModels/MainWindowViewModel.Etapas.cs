using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// "O que falta" no projeto: etapas com o estado e o botão para a tela certa. Arquivo próprio.
public sealed partial class MainWindowViewModel
{
    public ProjectStepsViewModel? ProjectSteps { get; private set; }

    public void OpenProjectSteps() => OpenProjectSteps(beside: false);

    /// <summary>Com <paramref name="beside"/>, abre ao lado das vistas, para o 3D seguir à mostra.</summary>
    public void OpenProjectSteps(bool beside)
    {
        if (ProjectSteps is null)
        {
            ProjectSteps = new ProjectStepsViewModel(_l, () => Session.Document, () => Results,
                () => new[] { MemberChecks, ConcreteChecks, TimberChecks }.Where(c => c is not null).SelectMany(c => c!.Rows.Select(r => r.Result)).ToList(), id => Registry.Run(id));
            Session.Changed += (_, _) => ProjectSteps.Refresh();
        }

        ProjectSteps.Refresh();
        if (beside)
            Dock.AddBeside(ProjectSteps);
        else
            Dock.AddDocument(ProjectSteps);
    }

    /// <summary>
    /// Aprovada a última proposta (a estrutura do "Propor estrutura", por exemplo), encadeia o próximo passo: o 3D na frente,
    /// "O que falta" ao lado com a primeira etapa por fazer destacada e o que falta nela na mensagem (coordenador, 26/12).
    /// </summary>
    private void ChainNextStep()
    {
        ShowGenerated(true);
        OpenProjectSteps(beside: true);
        if (Dock.View3D is { } view)
            Dock.ActivateView(view);
        Message = ProjectSteps!.Next is { } next ? _l.Format("steps.next", next.Title, next.Detail) : _l["steps.summary.ready"];
    }
}
