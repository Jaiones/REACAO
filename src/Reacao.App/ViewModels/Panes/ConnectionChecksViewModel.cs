using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Editor.Results;

using Reacao.App.ViewModels;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma ligação na aba de resultados: tipo, nó, combinação que governa, aproveitamento e a trilha. Agrupada, é a mais solicitada das iguais.</summary>
public sealed record ConnectionCheckLine(int Id, string Kind, int Node, string Combination, string Shear, double? Utilization, string Status, string Trail)
{
    /// <summary>"12: 3, 5 a 9…" com o número de ligações iguais e quais são; vazio quando a linha é de uma só.</summary>
    public string Alike { get; init; } = "";

    /// <summary>Nós das ligações que a linha representa.</summary>
    public IReadOnlyList<int> Nodes { get; init; } = [Node];
}

/// <summary>
/// Verificação das ligações do modelo na aba Resultados (pendência da Interface B, depois da 8.4): chama
/// <see cref="ConnectionChecks.Run"/> com os esforços do último cálculo e lista cada ligação com o aproveitamento e a
/// trilha. Escolher uma linha seleciona o nó; o duplo clique abre o módulo Ligações nela.
/// </summary>
public sealed partial class ConnectionChecksViewModel : Document
{
    private readonly Localizer _l;

    public ConnectionChecksViewModel(Localizer l)
    {
        _l = l;
        Id = "ConnectionChecks";
        CanClose = true;
        CanFloat = true;
        Title = l["connchecks.title"];
        l.OnLanguageChange(this, () => Title = _l["connchecks.title"]);
    }

    public ObservableCollection<ConnectionCheckLine> Rows { get; } = [];

    [ObservableProperty]
    private ConnectionCheckLine? _selected;

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Cor de cada nó com ligação, nas cores da verificação das barras; nula antes de verificar.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _nodeColors;

    /// <summary>Uma linha por grupo de ligações iguais, a da mais solicitada; desligado, uma por ligação.</summary>
    [ObservableProperty]
    private bool _grouped = true;

    private List<(ConnectionCheckLine Line, bool Leads)> _lines = [];

    partial void OnGroupedChanged(bool value) => Fill();

    private void Fill()
    {
        Rows.Clear();
        foreach (var (line, leads) in _lines)
        {
            if (!Grouped)
                Rows.Add(line with { Alike = "", Nodes = [line.Node] });
            else if (leads)
                Rows.Add(line);
        }
    }

    /// <summary>Seleciona os nós das ligações da linha nas vistas.</summary>
    public Action<IReadOnlyList<int>>? SelectNodes { get; set; }

    /// <summary>Abre o módulo Ligações na ligação (duplo clique).</summary>
    public Action<int>? OpenConnection { get; set; }

    partial void OnSelectedChanged(ConnectionCheckLine? value)
    {
        if (value is not null)
            SelectNodes?.Invoke(value.Nodes);
    }

    private int _run;

    /// <summary>Tela fechada: a verificação em andamento não preenche nem pinta mais nada.</summary>
    public void Abandon() => _run++;

    /// <summary>Verifica as ligações do modelo calculado em segundo plano.</summary>
    public async Task RunAsync(ResultSet set)
    {
        var run = ++_run; // só a última verificação preenche a tela
        _lines = [];
        Rows.Clear();
        NodeColors = null;
        if (set.Model is not { } model)
            return;
        if (model.Connections.Count == 0)
        {
            Message = _l["connchecks.none"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (!forces.Combinations.Any(c => c.Ultimate))
        {
            Message = set.Messages.FirstOrDefault(m => m.Code == MemberChecksViewModel.MemoryShortCode) is { } memory ? memory.Text
                : _l[set.Messages.Any(m => m.Code == Reacao.Editor.Results.AnalysisRunner.CombinationsMissingCode) ? "checks.combinationsNotGenerated" : "checks.noCombinations"];
            return;
        }

        IsBusy = true;
        Message = _l["checks.running"];
        try
        {
            var results = await Work.RunAsync(_l["progress.stage.connections"], (_, _) => forces.ConnectionChecks());
            if (run != _run)
                return;
            var groups = ConnectionGroups.Of(model, results);
            var all = groups.SelectMany(g => g.All.Select(r => (Line: Line(r, g), Leads: r == g.Governing))).OrderByDescending(r => r.Line.Utilization ?? -1).ToList();
            var lines = all.Select(x => x.Line).ToList();
            // Nó com mais de uma ligação fica com a pior (a lista já vem da pior para a melhor).
            NodeColors = lines.GroupBy(r => r.Node).ToDictionary(g => g.Key, g => g.First().Utilization is { } u
                ? MemberChecksViewModel.BandOf(u) : MemberChecksViewModel.Unchecked);
            _lines = all;
            Fill();
            Message = _l.Format("checks.summary", lines.Count(r => r.Utilization <= 1), lines.Count(r => r.Utilization > 1),
                lines.Count(r => r.Utilization is null))
                + " " + _l.Format("connchecks.groups", lines.Count, groups.Count);
        }
        catch (OperationCanceledException) when (run == _run)
        {
            _lines = [];
            Rows.Clear();
            NodeColors = null;
            Message = _l["checks.cancelled"];
        }
        finally
        {
            if (run == _run)
                IsBusy = false;
        }
    }

    /// <summary>Quem mostra o andamento e o Cancelar (a janela principal); sem janela, roda direto.</summary>
    public ILongWork Work { get; set; } = DirectWork.Instance;

    private ConnectionCheckLine Line(ConnectionCheckResult r, ConnectionCheckGroup g)
    {
        if (g.All.Count < 2)
            return Line(r);
        var ids = ConnectionGroups.Ids(g.All.Select(x => x.Connection.Id));
        var line = Line(r);
        return line with
        {
            Alike = $"{g.All.Count}: {ids}",
            Nodes = [.. g.All.Select(x => x.Connection.Node).Distinct()],
            Trail = r == g.Governing ? _l.Format("connchecks.group.trail", g.All.Count, ids) + "\n\n" + line.Trail : line.Trail,
        };
    }

    private ConnectionCheckLine Line(ConnectionCheckResult r)
    {
        var c = r.Connection;
        var kind = _l["connections.kind." + Modules.Ligacoes.ConnectionsViewModel.KindOf(c)];
        if (r.Problem is not null || r.Trail is null)
            return new(c.Id, kind, c.Node, "", "", null, _l["checks.status.NotChecked"], r.Problem ?? "");
        var verdicts = r.Trail.All().Select(s => s.Verdict).OfType<TrailVerdict>().ToList();
        double? u = verdicts.Count == 0 ? null : Math.Round(verdicts.Max(v => v.Utilization), 3);
        var ok = verdicts.All(v => v.Ok);
        return new(c.Id, kind, c.Node, r.Combination ?? "", r.Shear > 0 ? r.Shear.ToString("0.0", _l.Culture) : "", u,
            _l[u is null ? "checks.status.NotChecked" : !ok ? "checks.status.Fails"
                : r.Pending.Count > 0 ? "checks.status.Pending" // pendência nunca sai como "atende"
                : r.Trail.All().Any(s => s.Id.EndsWith(".aviso", StringComparison.Ordinal)) ? "checks.status.OkWarning" : "checks.status.Ok"], r.Trail.ToText());
    }
}
