using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Comparar o projeto aberto com outra revisão gravada (outro .reacao): o que mudou no modelo e no aproveitamento, na tela
// e num capítulo do memorial. A revisão anterior é calculada e verificada aqui, com os critérios gravados nela.
public sealed partial class MainWindowViewModel
{
    // Capítulo da última comparação; entra no memorial enquanto o cálculo e o modelo forem os mesmos.
    private (ResultSet Set, StructuralModel Model, MemorialChapter Chapter)? _revision;

    public void CompareRevision() => Track(CompareRevisionAsync());

    public async Task<RevisionComparison?> CompareRevisionAsync(string? path = null)
    {
        var set = CurrentResults();
        if (!set.HasResults)
        {
            Message = _l["revision.needResults"];
            return null;
        }

        path ??= await Files.PickOpenAsync();
        if (path is null)
            return null;
        StructuralModel previous;
        try
        {
            // shortcut: perfis do usuário gravados no arquivo antigo não são registrados no catálogo (a seção já traz as propriedades).
            previous = ModelBridge.ToModel(ModelBridge.FromModel(ModelFile.Load(path)));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.openError.title"], e.Message);
            return null;
        }

        var model = MemorialModel();
        RevisionComparison comparison;
        try
        {
            comparison = await RunAsync(_l["revision.stage"], (progress, token) =>
            {
                var document = ModelBridge.FromModel(previous);
                var old = AnalysisRunner.Run(document, 0, token, progress, document.Analysis.PDelta.Enabled);
                var before = old.HasResults ? ProjectMemorial.BuildWithProgress(previous, old, ApostilaLevel.Technical, null, progress, token) : null;
                var after = BuildMemorial(model, set, ApostilaLevel.Technical, null, progress, token);
                return RevisionComparison.Of(previous, model, before, after);
            });
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        lock (_memorialLock)
            _revision = (set, model, comparison.Chapter(Path.GetFileName(path)));
        var c = _l.Culture;
        string U(double? u) => u is { } v ? v.ToString("0.00", c) : "—";
        var rows = comparison.Model.Select(x => new RunComparisonRow(x.What, x.Before, x.After, ""))
            .Concat(comparison.Utilization.Select(x => new RunComparisonRow(_l.Format("revision.utilization", x.Element), U(x.Before), U(x.After),
                x is { Before: { } a, After: { } b } ? (b - a).ToString("+0.00;-0.00;0.00", c) : "—")))
            .ToList();
        if (rows.Count == 0)
            rows.Add(new(_l["revision.same"], "", "", ""));
        Message = _l.Format("revision.done", comparison.Model.Count, comparison.Utilization.Count);
        await Dialogs.ShowRunComparisonAsync(_l.Format("revision.title", Path.GetFileName(path)), rows);
        return comparison;
    }

    // O memorial guardado não leva a comparação: ela entra por cima, só no documento do mesmo cálculo.
    private ApostilaDocument WithRevision(ApostilaDocument doc, StructuralModel model, ResultSet set)
    {
        lock (_memorialLock)
            return _revision is { } r && ReferenceEquals(r.Set, set) && ReferenceEquals(r.Model, model) ? doc with { Opening = [.. doc.Opening, r.Chapter] } : doc;
    }
}
