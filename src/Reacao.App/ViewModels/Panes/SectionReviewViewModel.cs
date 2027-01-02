using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma peça da conferência: marcada entra na troca.</summary>
public sealed partial class SectionReviewRowViewModel(SectionReviewRow row) : ObservableObject
{
    public SectionReviewRow Row { get; } = row;

    [ObservableProperty]
    private bool _include = row.Ok && (row.Before != row.After || row.Torsion is not null);

    public bool CanInclude => Row.Before != Row.After || Row.Torsion is not null;

    public string Name => Localizer.Instance.Format(Row.Column ? "secreview.column" : "secreview.beam", Row.Member);

    public string Before => Row.Before;

    public string After => Row.Torsion is null ? Row.After : Localizer.Instance.Format("secreview.torsionNeglected", Row.After);

    public string UtilizationBefore => Row.UtilizationBefore.ToString("0.00", Localizer.Instance.Culture) + (Row.GoverningBefore is { } g ? $" ({g})" : "");

    public string UtilizationAfter => (Row.UtilizationAfter?.ToString("0.00", Localizer.Instance.Culture) ?? "—") + (!Row.Ok && Row.GoverningAfter is { } g ? $" ({g})" : "");

    public string Status => Localizer.Instance[Row.Ok ? (Row.Torsion is null ? "secreview.status.ok" : "secreview.status.compatibility")
        : Row.Equilibrium ? "secreview.status.equilibrium"
        : Row.Before == Row.After ? "secreview.status.none" : "secreview.status.still"];
}

/// <summary>
/// Janela "Conferir seções da proposta" (<see cref="ConcreteSectionReview"/>): calcula, verifica e sugere a seção das peças de
/// concreto que reprovam, fora da tela, com progresso e cancelamento; o usuário marca as trocas e aplica num passo de desfazer.
/// </summary>
public sealed partial class SectionReviewViewModel(Localizer l, ModelDocument document) : ObservableObject
{
    private CancellationTokenSource? _run;

    /// <summary>Análise já feita do documento aberto: a primeira volta usa ela em vez de calcular de novo.</summary>
    public Reacao.Editor.Results.ResultSet? Linear { get; init; }

    public ObservableCollection<SectionReviewRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _message = "";

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _run = run;
        Rows.Clear();
        IsBusy = true;
        Message = l.Format("secreview.progress", "…");
        var gate = new object();
        var finished = false;
        var progress = new Progress<string>(n =>
        {
            lock (gate)
                if (!finished && !run.IsCancellationRequested)
                    Message = l.Format("secreview.progress", n);
        });
        try
        {
            var linear = Linear;
            Func<ModelDocument, Reacao.Editor.Results.ResultDesignForces>? analyze = linear is { HasResults: true }
                ? d => ReferenceEquals(d, document) ? new(linear) : new(Reacao.Editor.Results.AnalysisRunner.Run(d, version: 0, run.Token))
                : null;
            var result = await Task.Run(() => ConcreteSectionReview.Run(document, analyze, progress, run.Token), run.Token);
            lock (gate)
                finished = true;
            foreach (var r in result.Rows)
                Rows.Add(new SectionReviewRowViewModel(r));
            Message = result.Rows.Count == 0 && result.FailingBefore == 0
                ? l.Format("secreview.allOk", result.Analyses)
                : l.Format("secreview.done", result.FailingBefore, result.FailingAfter, result.Analyses);
        }
        catch (OperationCanceledException)
        {
            Message = l["secreview.cancelled"];
        }
        finally
        {
            IsBusy = false;
            if (_run == run)
                _run = null;
        }
    }

    public void Cancel() => _run?.Cancel();

    /// <summary>Trocas marcadas num passo de desfazer; nulo sem nenhuma.</summary>
    public EditCommand? Accept() => ConcreteSectionReview.Accept([.. Rows.Where(r => r.Include && r.CanInclude).Select(r => r.Row)]);
}
