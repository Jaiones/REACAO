using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    public AlignBeamsViewModel? AlignBeams { get; private set; }

    /// <summary>Abre a tela que alinha as vigas de concreto quase em linha, com o antes e o depois.</summary>
    public void OpenAlignBeams()
    {
        if (AlignBeams is null)
        {
            AlignBeams = new AlignBeamsViewModel(_l, () => Session.Document, edit => Session.History.Execute(edit), members => Interaction.Selection = members);
            Session.Changed += (_, _) =>
            {
                if (AlignBeams.Owner is Dock.Model.Core.IDock { VisibleDockables: { } open } && open.Contains(AlignBeams))
                    AlignBeams.Refresh();
            };
        }

        AlignBeams.Refresh();
        Dock.AddDocument(AlignBeams);
    }
}
