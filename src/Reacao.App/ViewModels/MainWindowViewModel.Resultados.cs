using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Ações da aba Resultados que não são de exibição (exportar). Arquivo próprio da frente de resultados.
public sealed partial class MainWindowViewModel
{
    public void ExportResults() => Track(ExportResultsAsync());

    /// <summary>Pergunta onde gravar e grava o CSV dos resultados (casos e combinações) do último cálculo.</summary>
    public async Task ExportResultsAsync()
    {
        if (!HasResults)
            return;
        var path = await Files.PickCsvSaveAsync((Session.FileName ?? ExampleName ?? _l["title.untitled"]) + "-resultados");
        if (path is null)
            return;
        try
        {
            await File.WriteAllTextAsync(path, ResultsCsv.Write(ResultsView.Scene, ResultsView.Set), new System.Text.UTF8Encoding(true));
            Message = _l.Format("results.export.done", path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.saveError.title"], e.Message);
        }
    }
}
