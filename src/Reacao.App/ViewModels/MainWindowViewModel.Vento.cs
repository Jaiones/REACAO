using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Assistente de vento (5.1d). Arquivo próprio para a frente de vento não mexer nos outros trechos.
public sealed partial class MainWindowViewModel
{
    public WindViewModel? Wind { get; private set; }

    /// <summary>Abre o assistente de vento da NBR 6123 (dados do projeto e geração dos casos sobre os panos).</summary>
    public void OpenWind()
    {
        if (Wind?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(Wind))
            Wind = new WindViewModel(_l, ApplyWindCases) { SelectedMembers = () => Interaction.Selection.Members };
        Wind.Refresh(Session.Document);
        Dock.AddDocument(Wind);
    }

    /// <summary>
    /// Casos de vento gerados e, no mesmo passo do desfazer, as combinações da NBR 8681 refeitas (as do usuário ficam):
    /// sem isso o usuário novo calculava sem combinação com vento e não sabia por quê.
    /// </summary>
    private void ApplyWindCases(Reacao.Editor.Editing.EditCommand edit)
    {
        Session.History.BeginTransaction("edit.windWithCombinations");
        Session.History.Execute(edit);
        var (entries, _, failed) = Reacao.Editor.Editing.CombinationEdits.Nbr8681(Session.Document);
        if (!failed && entries.Count > 0)
            Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.ReplaceGenerated(entries));
        Session.History.Commit();
        // O resumo e os avisos ficam no fim do painel, fora da vista: a barra diz que gerou e onde ler (percurso de 26/12).
        Message = _l.Format("wind.applied", Session.Document.LoadCases.Count(c => c.Nature == Reacao.Core.Model.LoadNature.Wind),
            failed ? 0 : entries.Count);
    }
}
