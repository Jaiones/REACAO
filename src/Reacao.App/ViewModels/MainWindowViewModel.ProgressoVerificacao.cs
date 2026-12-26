using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Progresso e Cancelar também na verificação e no memorial (pedido do Motor, 25/12, antes de subir o limite de 2.000
// combinações: a verificação do aço do galpão com ponte leva minutos). Usa o mesmo cartão do cálculo.
public sealed partial class MainWindowViewModel : ILongWork
{
    /// <summary>Título do cartão de progresso ("Calculando", "Verificando"...).</summary>
    [ObservableProperty]
    private string _progressTitle = "";

    public async Task<T> RunAsync<T>(string stage, Func<IProgress<AnalysisProgress>, CancellationToken, T> work)
    {
        if (IsRunning) // outro trabalho já tem o cartão
            return await DirectWork.Instance.RunAsync(stage, work);
        IsRunning = true;
        Ribbon.RefreshState();
        using var cancel = new CancellationTokenSource();
        _analysisCancel = cancel;
        var before = StatusBar.Analysis;
        StartProgress(stage);
        ProgressTitle = _l["progress.title.checks"];
        var gate = new object();
        var finished = false;
        var progress = new Progress<AnalysisProgress>(p =>
        {
            lock (gate)
            {
                if (finished)
                    return;
                ProgressPercent = p.Total > 0 ? 100.0 * p.Done / p.Total : null;
                StatusBar.Analysis = p.Current.Length == 0 ? stage : _l.Format("progress.work", stage, p.Current);
            }
        });
        try
        {
            // shortcut: o que não olha o token (ligações) segue até o fim em segundo plano depois do Cancelar; a tela
            // descarta o resultado. Passar o token à verificação das ligações quando ela aceitar.
            var result = await Task.Run(() => work(progress, cancel.Token), cancel.Token).WaitAsync(cancel.Token);
            lock (gate)
                finished = true;
            StatusBar.Analysis = before;
            return result;
        }
        catch (OperationCanceledException)
        {
            lock (gate)
                finished = true;
            StatusBar.Analysis = _l["progress.cancelled"];
            throw;
        }
        finally
        {
            lock (gate)
                finished = true;
            _analysisCancel = null;
            IsRunning = false;
            Ribbon.RefreshState();
        }
    }
}
