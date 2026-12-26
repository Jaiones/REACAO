namespace Reacao.App.ViewModels;

public partial class MainWindowViewModel
{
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
