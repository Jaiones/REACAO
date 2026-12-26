using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Peças definidas à mão (formato 29, ADR 00197): o Motor verifica a peça inteira (flambagem, Lb e flecha).
public sealed partial class MainWindowViewModel
{
    public void JoinPiece()
    {
        var d = Session.Document;
        var (chain, problem) = PieceEdits.Check(d, Interaction.Selection.Members);
        if (chain is null)
        {
            Message = _l.Format("piece.refused", problem ?? "");
            return;
        }

        var name = PieceEdits.NextName(d);
        Session.History.Execute(PieceEdits.Create(name, chain));
        Message = _l.Format("piece.created", name, chain.Count);
    }

    public void SplitPiece()
    {
        var d = Session.Document;
        var names = Interaction.Selection.Members.Select(id => PieceEdits.PieceOf(d, id)?.Name).OfType<string>().Distinct().ToList();
        if (names.Count == 0)
            return;
        Session.History.BeginTransaction("edit.piece.remove", string.Join(", ", names));
        foreach (var name in names)
            Session.History.Execute(PieceEdits.Remove(name));
        Session.History.Commit();
        Message = _l.Format("piece.removed", string.Join(", ", names));
    }

    /// <summary>Numeração automática por pavimento, como no Eberick; os nomes ficam editáveis no inspetor da barra.</summary>
    public void NumberPieces()
    {
        NumberingReport? r = null;
        if (!Session.History.Execute(NamingEdits.Number(x => r = x)) || r is null)
        {
            Message = _l["piece.numbered.none"];
            return;
        }

        Message = _l.Format("piece.numbered", r.Columns, r.Beams, r.Slabs);
    }

    public bool HasPieceSelection => Interaction.Selection.Members.Any(id => PieceEdits.PieceOf(Session.Document, id) is not null);
}
