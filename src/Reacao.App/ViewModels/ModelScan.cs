using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Core.Diagnostics;
using Reacao.Core.Validation;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

/// <summary>
/// Varredura do Verificar modelo (item 5 da avaliação de 03/12, ADR 0027): roda a verificação do núcleo e diz, para cada
/// verificação da lista oficial do Motor (<see cref="ModelValidator.Checks"/>, #70), se passou. Os problemas aparecem
/// como antes (erro e aviso, com os elementos); o que passou vem com ✓, o título da verificação e a contagem do que foi
/// olhado; o que só a interface sabe (casos vazios, materiais sem tipo, barras só tração, camadas escondidas) vem como
/// observação. As verificações da etapa de análise só rodam no cálculo e ficam fora da lista de ✓.
/// </summary>
public static class ModelScan
{
    /// <summary>Verificações que o Verificar confere sem calcular (etapas do modelo e dos casos de carga).</summary>
    public static IReadOnlyList<ValidationCheck> Checks { get; } = ModelValidator.Checks.Where(c => c.Stage != ValidationStage.Analysis).ToList();

    /// <summary>Mensagens da varredura: problemas primeiro (como a verificação de sempre), depois as observações e os ✓.</summary>
    public static IReadOnlyList<ResultMessage> Run(ModelDocument d, Localizer l)
    {
        var problems = AnalysisRunner.Verify(d);
        var result = new List<ResultMessage>(problems);
        // O cálculo recusa modelo sem casos (ResultSet, SEM_CASOS): Verificar avisa antes, em vez de dizer "sem problemas".
        if (d.LoadCases.Count == 0 && !problems.Any(p => p.Code == "SEM_CASOS"))
            result.Add(new ResultMessage(MessageSeverity.Error, "SEM_CASOS", "", []));
        var failed = problems.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        var english = l.Language.StartsWith("en", StringComparison.Ordinal);

        foreach (var check in Checks)
        {
            if (check.Diagnostics.Any(failed.Contains) || (check.Code == "MODELO_PLANO" && d.Space != ModelSpace.PlaneXZ))
                continue;
            int? count = check.Code switch
            {
                "ELEMENTOS" => d.Members.Count + d.Shells.Count + d.Solids.Count,
                "APOIOS" or "EIXOS_DOS_APOIOS" => d.Supports.Count,
                "COORDENADAS" or "NOS_COINCIDENTES" or "NOS_SOLTOS" => d.Nodes.Count,
                "GEOMETRIA_DAS_BARRAS" or "PROPRIEDADES_DAS_BARRAS" or "LIGACOES_DAS_BARRAS" => d.Members.Count,
                "CASCAS" => d.Shells.Count + d.Plates.Count, // as lajes viram cascas no cálculo
                "SOLIDOS" => d.Solids.Count,
                "RESTRICOES" => d.RigidBodies.Count + d.EqualConstraints.Count,
                "ESTACAS" => d.PileGroups.Count,
                "DIAFRAGMAS" => d.Diaphragms.Count,
                "CARGAS" => d.LoadCases.Sum(x => x.Loads.Count),
                _ => null,
            };
            var title = english ? check.TitleEn : check.TitlePt;
            result.Add(new ResultMessage(MessageSeverity.Ok, check.Code, count is { } n ? $"{title} ({n.ToString(l.Culture)})" : title, []));
        }

        // O que só a interface confere (observações; não impedem o cálculo).
        if (IsPlanarIn3D(d))
            result.Add(new ResultMessage(MessageSeverity.Warning, "scan.planarIn3d", l["scan.planarIn3d"], []));
        if (WindEdits.IsStale(d))
            result.Add(new ResultMessage(MessageSeverity.Warning, "scan.windStale", l["scan.windStale"], []));
        foreach (var lc in d.LoadCases.Where(x => x.Loads.Count == 0 && !x.IncludeSelfWeight))
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.emptyCase", l.Format("scan.emptyCase", lc.Name), []));

        foreach (var m in d.MaterialsInUse.Where(m => m.Kind == MaterialKind.Unspecified))
        {
            var (members, shells, _) = MaterialEdits.Usage(d, m);
            var refs = d.Members.Values.Where(x => x.Material == m).Select(x => new EntityRef(EntityKind.Member, x.Id)).ToList();
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.materialKind", l.Format("scan.materialKind", m.Name, members + shells), refs));
        }

        var limited = d.Members.Values.Where(m => m.AxialLimit != AxialLimit.None).ToList();
        if (limited.Count > 0)
        {
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.axial",
                l.Format("scan.axial", limited.Count(m => m.AxialLimit == AxialLimit.TensionOnly), limited.Count(m => m.AxialLimit == AxialLimit.CompressionOnly)),
                limited.Select(m => new EntityRef(EntityKind.Member, m.Id)).ToList()));
        }

        // Tirantes (lote C de 05/12, ADR 0037): quadro fechado e par do X, como o CYPE confere.
        var (open, lonely, mismatched) = BracingEdits.Review(d);
        foreach (var (key, ids) in new[] { ("scan.ties.open", open), ("scan.ties.lonely", lonely), ("scan.ties.mismatched", mismatched) })
        {
            if (ids.Count > 0)
                result.Add(new ResultMessage(MessageSeverity.Warning, key, l.Format(key, ids.Count, string.Join(", ", ids.Take(8))),
                    ids.Select(id => new EntityRef(EntityKind.Member, id)).ToList()));
        }

        var hidden = d.Layers.Where(x => !x.Visible).ToList();
        if (hidden.Count > 0)
        {
            var count = hidden.Sum(x => { var (n, mm, s, _) = LayerEdits.Count(d, x.Name); return n + mm + s; });
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.hiddenLayers",
                l.Format("scan.hiddenLayers", string.Join(", ", hidden.Select(x => x.Name)), count), []));
        }

        result.Add(new ResultMessage(MessageSeverity.Note, "scan.stability", l["scan.stability"], []));
        return result;
    }

    /// <summary>Resumo para a barra de status: verificações que passaram, erros e avisos.</summary>
    /// <summary>
    /// Teste de usuário novo (22/12): um pórtico desenhado no plano XZ num projeto espacial é mecanismo fora do plano
    /// (o cálculo diz "sem rigidez em Rx"). Verdadeiro quando há barras, nenhuma casca, laje ou sólido e todos os nós em Y = 0.
    /// </summary>
    public static bool IsPlanarIn3D(ModelDocument d) =>
        d.Space == ModelSpace.Space && d.Members.Count > 0 && d.Shells.Count + d.Plates.Count + d.Solids.Count == 0
        && d.Nodes.Values.All(n => Math.Abs(n.Y) < 1e-6);

    public static (int Ok, int Errors, int Warnings) Summary(IReadOnlyList<ResultMessage> messages) =>
        (messages.Count(m => m.Severity == MessageSeverity.Ok),
         messages.Count(m => m.Severity == MessageSeverity.Error),
         messages.Count(m => m.Severity == MessageSeverity.Warning));
}
