using Reacao.Codes.Memorial;
using Reacao.Editor.Reports;

namespace Reacao.App.ViewModels;

// Verificação em planilha: os elementos do memorial técnico guardado (os mesmos números da faixa de verificação).
public sealed partial class MainWindowViewModel
{
    public void ExportChecks() => Track(ExportChecksAsync());

    /// <summary>Pergunta onde gravar e grava o CSV; devolve o caminho (nulo sem resultado ou se cancelado).</summary>
    public async Task<string?> ExportChecksAsync()
    {
        var set = CurrentResults();
        if (!set.HasResults)
        {
            Message = _l["memberSheet.needResults"];
            return null;
        }

        var path = await Files.PickCsvSaveAsync((Session.FileName ?? ExampleName ?? _l["title.untitled"]) + "-verificacao");
        if (path is null)
            return null;
        var model = MemorialModel();
        string csv;
        try
        {
            csv = await RunAsync(_l["progress.stage.memorial"], (progress, token) =>
                ChecksCsv.Write(BuildMemorial(model, set, ApostilaLevel.Technical, null, progress, token)));
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        await File.WriteAllTextAsync(path, csv, new System.Text.UTF8Encoding(true));
        Message = _l.Format("checksExport.saved", path);
        return path;
    }
}
