using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// O resumo do projeto e o memorial montam o mesmo documento (as verificações de tudo, ~30 s no prédio de 8 pavimentos):
// a montagem fica guardada enquanto o resultado e o documento forem os mesmos (as duas referências; o documento é imutável
// e cada edição cria outro). Resultado velho já chega aqui vazio (CurrentResults).
public sealed partial class MainWindowViewModel
{
    private readonly object _memorialLock = new();
    private (ModelDocument Document, StructuralModel Model)? _memorialModel;
    private (ResultSet Set, StructuralModel Model, Lazy<ApostilaDocument> Doc)? _memorialBuilt;

    /// <summary>O modelo do documento atual, o mesmo objeto enquanto o documento não muda.</summary>
    private StructuralModel MemorialModel()
    {
        var document = Session.Document;
        lock (_memorialLock)
        {
            if (_memorialModel is { } m && ReferenceEquals(m.Document, document))
                return m.Model;
            var model = ModelBridge.ToModel(document);
            _memorialModel = (document, model);
            return model;
        }
    }

    /// <summary><see cref="ProjectMemorial.Build"/> guardado; o nível só muda o documento (o tutorial, que explica uma barra, é montado à parte).</summary>
    private ApostilaDocument BuildMemorial(StructuralModel model, ResultSet set, ApostilaLevel level, int? exampleMember,
        IProgress<Reacao.Editor.Results.AnalysisProgress>? progress, CancellationToken cancellationToken)
    {
        if (level == ApostilaLevel.Tutorial)
            return WithRevision(ProjectMemorial.BuildWithProgress(model, set, level, exampleMember, progress, cancellationToken), model, set);
        Lazy<ApostilaDocument> doc;
        lock (_memorialLock)
        {
            if (_memorialBuilt is not { } b || !ReferenceEquals(b.Set, set) || !ReferenceEquals(b.Model, model))
                _memorialBuilt = b = (set, model, new Lazy<ApostilaDocument>(() => ProjectMemorial.BuildWithProgress(model, set, ApostilaLevel.Technical, null, progress, cancellationToken)));
            doc = b.Doc;
        }

        try
        {
            return WithRevision(doc.Value with { Level = level }, model, set);
        }
        catch
        {
            lock (_memorialLock)
                if (_memorialBuilt is { } b && ReferenceEquals(b.Doc, doc))
                    _memorialBuilt = null; // a falha não fica guardada
            throw;
        }
    }
}
