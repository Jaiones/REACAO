using Dock.Model.Mvvm.Controls;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Resultado antigo nunca passa por atual: a tela que ficou aberta depois de uma edição (ou de um cálculo novo) diz
// "desatualizado" no título e perde as cores do 3D, e memorial, fundações e exportação não leem o cálculo velho.
public sealed partial class MainWindowViewModel
{
    // Telas abertas com números de um cálculo: o cálculo de cada uma e o sufixo posto no título (nulo: em dia).
    private readonly Dictionary<Document, (WeakReference<ResultSet> Set, string? Suffix)> _resultPanes = [];

    /// <summary>
    /// O último cálculo, ou vazio se o modelo mudou desde então. <paramref name="ignoring"/> tira dos dois documentos o que
    /// a tela edita e não invalida os esforços que ela lê (o módulo de ligações edita ligações, o de concreto, critérios).
    /// </summary>
    private ResultSet CurrentResults(Func<ModelDocument, ModelDocument>? ignoring = null) =>
        LastResults.HasResults && (ResultsAreCurrent || (ignoring is not null && _resultsDocument is { } calculated
            && AnalysisInput(ignoring(calculated)) == AnalysisInput(ignoring(Session.Document)))) ? LastResults : ResultSet.Empty;

    /// <summary>A tela acabou de se encher com os números de <paramref name="set"/>.</summary>
    private void ShowsResultsOf(Document pane, ResultSet set)
    {
        if (!_resultPanes.ContainsKey(pane))
        {
            WhenClosed(pane, () => _resultPanes.Remove(pane));
        }

        _resultPanes[pane] = (new WeakReference<ResultSet>(set), _resultPanes.GetValueOrDefault(pane).Suffix);
        MarkOutdatedPanes();
    }

    // A inscrição sai com a tela: senão cada tela fechada continuaria viva, com o cálculo dela junto.
    private void WhenClosed(Document pane, Action action)
    {
        EventHandler<Dock.Model.Core.Events.DockableClosedEventArgs>? closed = null;
        closed = (_, e) =>
        {
            if (e.Dockable != pane)
                return;
            Dock.DockableClosed -= closed;
            action();
        };
        Dock.DockableClosed += closed;
    }

    /// <summary>
    /// Outro projeto no lugar: o cálculo do anterior (gigabytes num prédio) sai da memória, as telas com os números dele
    /// fecham e a comparação de cálculos recomeça.
    /// </summary>
    private void ForgetResults()
    {
        if (!LastResults.HasResults)
            return;
        LastResults = ResultSet.Empty;
        _resultsDocument = null;
        _linearOf = null;
        _previousRun = _currentRun = null;
        lock (_memorialLock)
            (_memorialModel, _memorialBuilt) = (null, null);
        ResultsView.SetResults(ResultSet.Empty, ModelDocument.Empty());
        foreach (var pane in _resultPanes.Keys.ToList())
            Dock.CloseDockable(pane);
        _resultPanes.Clear();
        (MemberChecks, ConcreteChecks, TimberChecks, ConnectionChecks) = (null, null, null, null);
        (LoadReduction, GlobalStability, ProjectSummary) = (null, null, null);
        ShowCheckColors();
        Dock.Messages?.Show([]);
        StatusBar.Analysis = _l["status.noAnalysis"];
    }

    private bool IsOutdated(Document pane) => _resultPanes.TryGetValue(pane, out var p) && p.Suffix is not null;

    private void MarkOutdatedPanes()
    {
        if (_resultPanes.Count == 0)
            return;
        var current = CurrentResults();
        var changed = false;
        foreach (var (pane, (set, suffix)) in _resultPanes.ToList())
        {
            var outdated = !(set.TryGetTarget(out var shown) && ReferenceEquals(shown, current));
            if (outdated == suffix is not null)
                continue;
            changed = true;
            var mark = outdated ? " · " + _l["results.pane.outdated"] : null;
            _resultPanes[pane] = (set, mark);
            pane.Title = outdated ? pane.Title + mark : pane.Title.Replace(suffix!, "");
        }

        if (changed)
            ShowCheckColors();
    }

    /// <summary>Cores do 3D da última verificação em dia; sem nenhuma, as cores normais.</summary>
    private void ShowCheckColors()
    {
        (Display.PanelColorOverride, Display.LoadLabels) = (null, null);
        var members = _resultPanes.Keys.OfType<MemberChecksViewModel>().LastOrDefault(p => p.Colors is not null && !IsOutdated(p));
        Display.MemberColorOverride = members?.Colors;
        Display.PlateColorOverride = members?.PlateColors;
        Display.MemberHoverNotes = members?.HoverNotes;
        ResultsView.DesignView = members is not null;
        Display.NodeColorOverride = ConnectionChecks is { } c && !IsOutdated(c) ? c.NodeColors : null;
        PaintLoads();
    }
}
