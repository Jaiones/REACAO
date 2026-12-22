using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// Troca de perfil pela família do catálogo (pedido do João, 20/12): verifica cada perfil com os esforços do último
    /// cálculo e troca a seção da barra escolhida (desfazível); depois calcula e verifica de novo.
    /// </summary>
    public async Task SwapProfileAsync(int member)
    {
        if (!HasResults || !Session.Document.Members.ContainsKey(member))
            return;
        var swap = new ProfileSwapViewModel(_l, member, Session.Document, new ResultDesignForces(ResultsView.Set));
        if (!swap.HasFamily)
        {
            Message = _l["swap.noCatalog"];
            return;
        }

        // A janela abre na hora e vai se enchendo; fechada antes do fim, a verificação para.
        using var stop = new CancellationTokenSource();
        var load = swap.LoadAsync(stop.Token);
        var chosen = await Dialogs.PickReplacementAsync(swap);
        await stop.CancelAsync();
        await load;
        if (chosen is null)
            return;
        Session.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers([member], new Reacao.Editor.Editing.MemberChanges { Section = chosen }));

        // A rigidez nova muda os esforços: calcula e verifica de novo e volta a mostrar a barra trocada.
        await RunAnalysisAsync();
        if (!HasResults)
            return;
        await OpenMemberChecksAsync();
        MemberChecks?.ShowMember(member);
        Message = _l.Format("swap.done", member, chosen.Name);
    }
}
