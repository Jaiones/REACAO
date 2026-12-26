namespace Reacao.App.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>Uma linha por correção na faixa de mensagens, com os elementos que ela toca: clicar seleciona no modelo.</summary>
    internal IReadOnlyList<Reacao.Editor.Results.ResultMessage> SafetyRedoRows()
    {
        if (Session.SafetyRedo.Count == 0 && Session.SafetyMaybe.Count == 0)
            return [];
        var model = Session.BuildModel();
        return Session.SafetyRedo.Select(f => (Fix: f, Severity: Reacao.Editor.Results.MessageSeverity.Warning))
            .Concat(Session.SafetyMaybe.Select(f => (Fix: f, Severity: Reacao.Editor.Results.MessageSeverity.Note)))
            .Select(x => new Reacao.Editor.Results.ResultMessage(x.Severity, $"CORRECAO_SEGURANCA_{x.Fix.Level}",
                _l.Format(x.Severity == Reacao.Editor.Results.MessageSeverity.Warning ? "open.safetyRedo.row" : "open.safetyMaybe.row", $"{x.Fix.Redo} (#{x.Fix.Pr})"),
                x.Fix.Targets(model).ToList()))
            .ToList();
    }

    /// <summary>Aviso do projeto gravado antes de correções contra a segurança, com o que refazer; vazio se não há.</summary>
    internal string SafetyRedoMessage()
    {
        string List(IReadOnlyList<Reacao.Editor.Session.SafetyFixes.Fix> fixes)
        {
            var items = fixes.Select(f => $"{f.Redo} (#{f.Pr})").Distinct().ToList();
            return string.Join("; ", items.Take(8)) + (items.Count > 8 ? _l.Format("open.safetyRedo.more", items.Count - 8) : "");
        }

        return string.Join(" ", new[]
        {
            Session.SafetyRedo.Count > 0 ? _l.Format("open.safetyRedo", List(Session.SafetyRedo)) : "",
            Session.SafetyMaybe.Count > 0 ? _l.Format("open.safetyMaybe", List(Session.SafetyMaybe)) : "",
        }.Where(s => s.Length > 0));
    }
}
