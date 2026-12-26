using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Um item da revisão: o grupo (cargas sem destino, nós soltos...) e o texto.</summary>
public sealed record ReviewRow(string Group, string Item);

/// <summary>
/// Revisão do modelo na tela: a mesma lista do <c>reacao_revisar_modelo</c> do assistente
/// (<see cref="AssistantReports.Review"/>), para o engenheiro ver sem o assistente o que se perde ou fica sem verificar:
/// cargas sem destino, nós soltos, panos sem vento, verificações omitidas e as demais mensagens. Só consulta.
/// </summary>
public sealed partial class ModelReviewViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<ModelDocument> _document;
    private readonly Func<ResultSet?> _results;

    public ModelReviewViewModel(Localizer l, Func<ModelDocument> document, Func<ResultSet?> results)
    {
        _l = l;
        _document = document;
        _results = results;
        Id = "ModelReview";
        CanClose = true;
        CanFloat = true;
        Title = l["review.title"];
        l.OnLanguageChange(this, () => Title = _l["review.title"]);
    }

    public ObservableCollection<ReviewRow> Rows { get; } = [];

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    private bool _isBusy;

    /// <summary>Revisão mais recente (para os testes e para quem quiser o relatório inteiro).</summary>
    public ReviewReport? Report { get; private set; }

    /// <summary>Roda as verificações fora da tela, com o cálculo que a tela já tem ou calculando; o documento é o de agora.</summary>
    public async Task RunAsync()
    {
        IsBusy = true;
        Message = _l["review.running"];
        try
        {
            var document = _document();
            if (_results() is { } calculated)
                AssistantReports.Reuse(document, calculated);
            var report = await Task.Run(() => AssistantReports.Review(document, ""));
            Report = report;
            Rows.Clear();
            void Add(string group, IEnumerable<string> items)
            {
                foreach (var item in items)
                    Rows.Add(new ReviewRow(_l["review.group." + group], item));
            }

            Add("findings", report.Achados.Select(f => f.Elementos.Count == 0 ? $"{f.Achado} {f.Tela}." : $"{f.Achado} ({string.Join(", ", f.Elementos)}) {f.Tela}."));
            Add("lost", report.CargasSemDestino.Select(m => m.Texto));
            Add("loose", report.NosSoltos.Select(m => m.Texto));
            Add("wind", report.PanosSemVento);
            var omitted = report.VerificacoesOmitidas;
            Add("notice", omitted.Aviso is { } a ? [a] : []);
            Add("outside", omitted.Fora);
            Add("notChecked", omitted.BarrasNaoVerificadas.Count == 0 ? [] : [_l.Format("review.members", string.Join(", ", omitted.BarrasNaoVerificadas))]);
            Add("pending", omitted.BarrasComPendencia);
            Add("connectionsNotChecked", omitted.LigacoesNaoVerificadas.Count == 0 ? [] : [_l.Format("review.connections", string.Join(", ", omitted.LigacoesNaoVerificadas))]);
            Add("foundationsNotChecked", omitted.FundacoesNaoVerificadas.Count == 0 ? [] : [_l.Format("review.foundations", string.Join(", ", omitted.FundacoesNaoVerificadas))]);
            Add("other", report.OutrasMensagens.Select(m => m.Texto));
            Message = report.Limpo ? _l["review.clean"] : _l.Format("review.summary", Rows.Count);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRefresh => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task Refresh() => RunAsync();
}
