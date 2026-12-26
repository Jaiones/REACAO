namespace Reacao.App.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>Aviso do projeto gravado antes de correções contra a segurança, com o que refazer; vazio se não há.</summary>
    internal string SafetyRedoMessage()
    {
        var redo = Session.SafetyRedo;
        if (redo.Count == 0)
            return "";
        var items = redo.Select(f => $"{f.Redo} (#{f.Pr})").Distinct().ToList();
        return _l.Format("open.safetyRedo", string.Join("; ", items.Take(8)) + (items.Count > 8 ? _l.Format("open.safetyRedo.more", items.Count - 8) : ""));
    }
}
