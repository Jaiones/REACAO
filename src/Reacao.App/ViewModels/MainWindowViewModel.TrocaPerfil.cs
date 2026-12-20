using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// Troca de perfil pela família do catálogo (pedido do João, 20/12): verifica cada perfil com os esforços do último
    /// cálculo e troca a seção da barra escolhida (desfazível). Os esforços não são refeitos: o aviso pede novo cálculo.
    /// </summary>
    public async Task SwapProfileAsync(int member)
    {
        if (!HasResults || !Session.Document.Members.ContainsKey(member))
            return;
        var swap = new ProfileSwapViewModel(_l, member, Session.Document, new ResultDesignForces(ResultsView.Set));
        if (!await swap.LoadAsync())
        {
            Message = swap.Message;
            return;
        }

        if (await Dialogs.PickReplacementAsync(swap) is not { } chosen)
            return;
        Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers([member], new Reacao.Editor.Editing.MemberChanges { Section = chosen }));
        Message = _l.Format("swap.done", member, chosen.Name);
    }
}
