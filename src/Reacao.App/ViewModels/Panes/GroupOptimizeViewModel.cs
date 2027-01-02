using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Um grupo da proposta: marcado entra na troca.</summary>
public sealed partial class GroupOptimizeRow(GroupChoice choice) : ObservableObject
{
    public GroupChoice Choice { get; } = choice;

    [ObservableProperty]
    private bool _include = choice.Ok && choice.Before != choice.After;

    public bool CanInclude => Choice.Ok && Choice.Before != Choice.After;

    public string Name => Choice.Name;

    public int Count => Choice.Members.Count;

    public string Before => Choice.Before;

    public string After => Choice.After;

    public string MassBefore => Choice.MassBefore.ToString("N0", Localizer.Instance.Culture);

    public string MassAfter => Choice.MassAfter.ToString("N0", Localizer.Instance.Culture);

    public string Percent => Choice.Ok ? Choice.Utilization.ToString("P0", Localizer.Instance.Culture) : "—";

    public string Status => !Choice.Ok ? Localizer.Instance["optgroups.status.none"] + (Choice.Reason is { } why ? ": " + why : "")
        : Choice.Before == Choice.After ? Localizer.Instance["optgroups.status.same"]
        : Localizer.Instance["optgroups.status.lighter"];
}

/// <summary>
/// Janela "Trocar pelo mais leve" por grupo de barras (Catálogo, GroupOptimizer): calcula e verifica de novo até os perfis
/// pararem de mudar, fora da tela, com progresso e cancelamento; o usuário marca os grupos e aplica num passo de desfazer.
/// </summary>
public sealed partial class GroupOptimizeViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly ModelDocument _document;
    private readonly Func<ModelDocument, Reacao.Codes.Design.IDesignForces?>? _analyze;
    private CancellationTokenSource? _run;

    public GroupOptimizeViewModel(Localizer l, ModelDocument document, Func<ModelDocument, Reacao.Codes.Design.IDesignForces?>? analyze = null)
    {
        _l = l;
        _document = document;
        _analyze = analyze;
        HasUserGroups = document.MemberGroups.Count > 0;
        // Projeto calculado em 2ª ordem (galpão gerado): a troca também, senão o perfil leve escolhido na 1ª ordem pode reprovar.
        _secondOrder = document.Analysis.PDelta.Enabled;
    }

    /// <summary>
    /// Análise linear já feita do documento aberto: a primeira volta da troca usa ela em vez de calcular de novo (no galpão de
    /// 10 × 20 m, 4 s dos 42 s). Com 2ª ordem a proposta calcula tudo, porque a análise da tela é linear.
    /// </summary>
    public Reacao.Editor.Results.ResultSet? Linear { get; init; }

    public ObservableCollection<GroupOptimizeRow> Rows { get; } = [];

    /// <summary>O modelo tem grupos de barras do usuário (formato 29): dá para escolher por eles em vez do tipo da barra.</summary>
    public bool HasUserGroups { get; }

    [ObservableProperty]
    private bool _byUserGroups;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private string _totals = "";

    public IReadOnlyList<OptimizeGroup> Groups => ByUserGroups ? GroupOptimizer.ByUserGroups(_document) : GroupOptimizer.ByRole(_document);

    partial void OnByUserGroupsChanged(bool value) => _ = RunAsync();

    /// <summary>Limita o deslocamento do topo dos pilares a H/n nas combinações de serviço (pedido do Catálogo: 300 marcado).</summary>
    [ObservableProperty]
    private bool _limitDrift = true;

    [ObservableProperty]
    private string _driftText = "300";

    /// <summary>n de H/n; nulo sem limite ou com texto que não é número maior que 1.</summary>
    public double? DriftRatio => LimitDrift && double.TryParse(DriftText.Replace(',', '.'), System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 1 ? n : null;

    partial void OnLimitDriftChanged(bool value) => _ = RunAsync();

    /// <summary>Cada análise da troca pela P-Delta: o perfil leve é escolhido com os efeitos de 2ª ordem. Mais lento. Começa marcada quando o projeto calcula com P-Delta.</summary>
    [ObservableProperty]
    private bool _secondOrder;

    partial void OnSecondOrderChanged(bool value) => _ = RunAsync();

    partial void OnDriftTextChanged(string value)
    {
        if (DriftRatio is not null)
            _ = RunAsync();
    }

    /// <summary>Monta a proposta; uma nova chamada cancela a anterior.</summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (_run is not null)
            await _run.CancelAsync();
        // Sem Dispose: a chamada seguinte e o Cancel ainda alcançam esta fonte depois que a volta dela terminou.
        var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _run = run;
        Rows.Clear();
        Totals = "";
        var groups = Groups;
        var ratio = DriftRatio;
        if (groups.Count == 0)
        {
            Message = _l["optgroups.none"];
            return;
        }

        IsBusy = true;
        Message = _l.Format("optgroups.progress", 1);
        // O Progress entrega na thread do pool, e um aviso atrasado chegava depois do fim e apagava a mensagem final.
        var gate = new object();
        var finished = false;
        var progress = new Progress<string>(n =>
        {
            lock (gate)
                if (!finished && !run.IsCancellationRequested)
                    Message = _l.Format("optgroups.progress", n);
        });
        try
        {
            // Lido uma vez: o Task.Run leria de novo na thread do pool, e marcar a caixa no meio misturava os dois modos.
            var secondOrder = SecondOrder;
            var analyze = _analyze ?? (Linear is { HasResults: true } linear && !secondOrder
                ? d => ReferenceEquals(d, _document) ? new Reacao.Editor.Results.ResultDesignForces(linear) : GroupOptimizer.Analyze(d)
                : null);
            var result = await Task.Run(() => GroupOptimizer.Run(_document, groups, analyze, progress: progress, cancellationToken: run.Token, driftRatio: ratio, secondOrder: secondOrder), run.Token);
            lock (gate)
                finished = true;
            foreach (var g in result.Groups)
                Rows.Add(new GroupOptimizeRow(g));
            Totals = _l.Format("optgroups.totals", result.MassBefore.ToString("N0", _l.Culture), result.MassAfter.ToString("N0", _l.Culture),
                result.MassBefore > 0 ? (1 - result.MassAfter / result.MassBefore).ToString("P0", _l.Culture) : "—");
            Message = (result.Blocked is { } blocked ? _l.Format("optgroups.blocked", result.Analyses, blocked) : result.Converged ? _l.Format("optgroups.done", result.Analyses) : _l.Format("optgroups.notConverged", result.Analyses))
                + (result.Skipped.Count > 0 ? " " + _l.Format("optgroups.skipped", string.Join(", ", result.Skipped)) : "")
                + (result.Drift is { } drift && ratio is { } n
                    ? " " + _l.Format(drift <= 1 ? "optgroups.drift.ok" : "optgroups.drift.over", drift.ToString("P0", _l.Culture), n.ToString("0", _l.Culture))
                    : "")
                // A troca termina na P-Delta; quando ela não fecha todas as combinações, o resultado é de 1ª ordem e a tela avisa.
                + (result.SecondOrder ? "" : " " + _l[secondOrder ? "optgroups.pDeltaLost" : "optgroups.firstOrder"])
                + (result.ConnectionsLost.Count > 0 ? " " + _l.Format("optgroups.connectionsLost", string.Join(", ", result.ConnectionsLost)) : "")
                + (result.JointGroups.Count > 0 ? " " + _l.Format("optgroups.jointGroups", string.Join(", ", result.JointGroups)) : "");
        }
        catch (OperationCanceledException)
        {
            if (_run == run)
                Message = _l["optgroups.cancelled"];
        }
        finally
        {
            if (_run == run)
            {
                IsBusy = false;
                _run = null;
            }
        }
    }

    public void Cancel() => _run?.Cancel();

    /// <summary>Troca dos grupos marcados num passo de desfazer; nulo sem grupo marcado.</summary>
    public EditCommand? Accept() =>
        Rows.Where(r => r.Include && r.CanInclude).Select(r => r.Choice).ToList() is { Count: > 0 } chosen ? GroupOptimizer.Accept(chosen) : null;
}
