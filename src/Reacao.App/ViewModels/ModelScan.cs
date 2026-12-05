using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

/// <summary>
/// Varredura do Verificar modelo (item 5 da avaliação de 03/12, ADR 0027): roda a verificação do núcleo e diz, para cada
/// grupo de verificações, o que foi conferido e se passou. Os problemas aparecem como antes (erro e aviso, com os
/// elementos); o que passou vem com ✓ e a contagem do que foi olhado; o que só a interface sabe (casos vazios,
/// materiais sem tipo, barras só tração, camadas escondidas) vem como observação.
/// </summary>
/// <remarks>
/// A lista dos grupos e das categorias é da interface, montada sobre os códigos atuais do <c>ModelValidator</c>; o
/// pedido à frente do Motor é uma lista oficial (<c>ModelValidator.Checks</c>). Categoria nova que não estiver aqui
/// continua aparecendo como problema; só não ganha a linha de ✓.
/// </remarks>
public static class ModelScan
{
    /// <summary>Grupo de verificações: chave do texto e as categorias do núcleo que ele cobre.</summary>
    public sealed record Check(string Key, IReadOnlyList<string> Categories);

    public static IReadOnlyList<Check> Checks { get; } =
    [
        new("scan.model", ["MODELO_VAZIO", "DOCUMENTO"]),
        new("scan.nodes", ["NO_INVALIDO", "NOS_COINCIDENTES", "NO_SOLTO"]),
        new("scan.members", ["BARRA_COMPRIMENTO_NULO", "BARRAS_SOBREPOSTAS", "PROPRIEDADE_INVALIDA"]),
        new("scan.releases", ["LIBERACAO_NAS_DUAS_PONTAS", "LIBERACOES_INSTAVEIS", "LIGACAO_INVALIDA"]),
        new("scan.supports", ["SEM_APOIOS", "EIXOS_DE_APOIO_INVALIDOS", "RESTRICAO_INVALIDA"]),
        new("scan.shells", ["CASCA_INVALIDA", "CASCA_EMPENADA", "FORA_DO_PLANO", "SOLIDO_INVALIDO"]),
        new("scan.constraints", ["DIAFRAGMA_INVALIDO"]),
        new("scan.loads", ["CARGA_FORA_DO_MODELO", "CARGA_NAO_FINITA"]),
        new("scan.combinations", ["COMBINACAO_NAO_SUPORTADA"]),
    ];

    /// <summary>Mensagens da varredura: problemas primeiro (como a verificação de sempre), depois as observações e os ✓.</summary>
    public static IReadOnlyList<ResultMessage> Run(ModelDocument d, Localizer l)
    {
        var problems = AnalysisRunner.Verify(d);
        var result = new List<ResultMessage>(problems);
        var failed = problems.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        var c = l.Culture;
        string N(int n) => n.ToString(c);

        foreach (var check in Checks)
        {
            if (check.Categories.Any(failed.Contains))
                continue;
            var counts = check.Key switch
            {
                "scan.model" => [N(d.Nodes.Count), N(d.Members.Count), N(d.Supports.Count), N(d.Shells.Count)],
                "scan.nodes" => [N(d.Nodes.Count)],
                "scan.members" => [N(d.Members.Count)],
                "scan.releases" => [N(d.Members.Values.Count(m => Classification.Of(m.ConnectionAtStart) != JointKind.Rigid
                    || Classification.Of(m.ConnectionAtEnd) != JointKind.Rigid))],
                "scan.supports" => [N(d.Supports.Count)],
                "scan.shells" => [N(d.Shells.Count), N(d.Solids.Count), N(d.Plates.Count)],
                "scan.constraints" => [N(d.Diaphragms.Count + d.RigidBodies.Count + d.EqualConstraints.Count)],
                "scan.loads" => [N(d.LoadCases.Sum(x => x.Loads.Count)), N(d.LoadCases.Count)],
                "scan.combinations" => [N(d.Combinations.Count)],
                _ => Array.Empty<string>(),
            };
            result.Add(new ResultMessage(MessageSeverity.Ok, check.Key, l.Format(check.Key + ".ok", counts), []));
        }

        // O que só a interface confere (observações; não impedem o cálculo).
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
    public static (int Ok, int Errors, int Warnings) Summary(IReadOnlyList<ResultMessage> messages) =>
        (messages.Count(m => m.Severity == MessageSeverity.Ok),
         messages.Count(m => m.Severity == MessageSeverity.Error),
         messages.Count(m => m.Severity == MessageSeverity.Warning));
}
